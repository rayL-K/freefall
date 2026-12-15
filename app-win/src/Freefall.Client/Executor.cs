using System.Text.Json.Nodes;
using System.Windows.Automation;
using Freefall.Core;

namespace Freefall.Client;

public sealed record StackedWindow(double X, double Y, double W, double H, bool IsTarget, string? Owner)
{
    public bool Contains(double px, double py) => px >= X && px < X + W && py >= Y && py < Y + H;
}

public sealed record ExecOutcome(
    bool Ok,
    string? Error = null,
    string Via = "none",
    double? PostedAt = null,
    Dictionary<string, string>? Observed = null,
    List<OSEvent>? Planned = null,
    PointD? Cursor = null,
    string? LocalNote = null
)
{
    public JsonObject ObservedJson()
    {
        var obj = new JsonObject { ["via"] = Via };
        if (Observed is not null)
        {
            foreach (var (k, v) in Observed)
            {
                obj[k] = v;
            }
        }
        return obj;
    }
}

public sealed class Executor
{
    public InputMode Mode { get; set; }
    public string? TargetApp { get; set; }
    public IEventPoster Poster { get; }
    public SessionClock Clock { get; }
    public HeldState Held { get; } = new();
    public int? LastPid { get; private set; }
    public bool PreferAx { get; set; } = true;
    public int PostedCount { get; private set; }

    private readonly int _ownPid = Environment.ProcessId;
    private AutomationElement? _lastFocused;

    public Func<List<StackedWindow>?> WindowStackProvider { get; set; }
    public Func<PointD> PointerLocationProvider { get; set; } = Displays.Pointer;

    public Executor(InputMode mode, string? targetApp = null, IEventPoster? poster = null, SessionClock? clock = null)
    {
        Mode = mode;
        TargetApp = targetApp;
        Poster = poster ?? (mode == InputMode.DryRun ? new DryRunPoster() : new Win32EventPoster());
        Clock = clock ?? new SessionClock();
        WindowStackProvider = DefaultWindowStack;
    }

    public string InputBackend => Mode switch
    {
        InputMode.DryRun => "none",
        InputMode.Background => "uia+postmessage",
        InputMode.Drive => "sendinput",
        _ => "none",
    };

    private List<StackedWindow>? DefaultWindowStack()
    {
        if (string.IsNullOrWhiteSpace(TargetApp)) return null;
        using var proc = WindowFinder.FindProcess(TargetApp);
        if (proc is null) return null;
        var targetPid = proc.Id;
        var own = OwnWindows.Snapshot();
        var outStack = new List<StackedWindow>();
        foreach (var r in own.TakingClicks)
        {
            outStack.Add(new StackedWindow(r.X, r.Y, r.Width, r.Height, false, "Freefall"));
        }
        foreach (var w in WindowFinder.EnumerateVisibleWindows())
        {
            if (w.Pid == _ownPid && own.ClickThroughHandles.Contains(w.Hwnd)) continue;
            outStack.Add(new StackedWindow(
                w.Bounds.X, w.Bounds.Y, w.Bounds.Width, w.Bounds.Height,
                w.Pid == targetPid && w.Pid != _ownPid,
                string.IsNullOrWhiteSpace(w.OwnerName) ? null : w.OwnerName));
        }
        return outStack;
    }

    public int? ResolveTargetPid(PointD? point)
    {
        if (!string.IsNullOrWhiteSpace(TargetApp))
        {
            using var p = WindowFinder.FindProcess(TargetApp);
            return p?.Id;
        }
        if (point is PointD pt)
        {
            var hitPid = WindowFinder.PidAtPoint(pt.X, pt.Y, _ownPid);
            if (hitPid is not null) return hitPid;
        }
        if (LastPid is not null) return LastPid;
        return WindowFinder.FrontmostApp(_ownPid)?.Pid;
    }

    public ExecOutcome Execute(Command cmd, Mapping? mapping)
    {
        var planHeld = Held.Clone();
        List<OSEvent> planned;
        try
        {
            planned = EventPlanner.Plan(cmd, mapping, planHeld);
        }
        catch (NoMappingException)
        {
            return new ExecOutcome(false, "no_frame_mapping", "none");
        }

        PointD? cursor = cmd.Point is (var px, var py) && mapping is not null
            ? new PointD(mapping.ToGlobal(px, py).X, mapping.ToGlobal(px, py).Y)
            : null;

        switch (Mode)
        {
            case InputMode.DryRun:
            {
                SyncHeldFrom(planHeld);
                foreach (var e in planned)
                {
                    Poster.Post(e, PostTarget.System);
                }
                return new ExecOutcome(
                    true,
                    Via: cmd.IsMutating || cursor is not null ? "dry-run" : "noop",
                    PostedAt: Clock.Now(),
                    Planned: planned,
                    Cursor: cursor);
            }
            case InputMode.Drive:
            {
                if (!string.IsNullOrWhiteSpace(TargetApp)
                    && planned.Any(e => e.Kind is OSEventKind.MouseDown or OSEventKind.Scroll || (e.Kind == OSEventKind.MouseUp && e.X.HasValue)))
                {
                    var stack = WindowStackProvider();
                    if (stack is null)
                    {
                        return new ExecOutcome(false, "no_target_app", "none", Planned: planned, Cursor: cursor);
                    }
                    var ptr = PointerLocationProvider();
                    foreach (var e in planned)
                    {
                        if (e.Kind is not (OSEventKind.MouseDown or OSEventKind.Scroll or OSEventKind.MouseUp)) continue;
                        var tx = e.X ?? ptr.X;
                        var ty = e.Y ?? ptr.Y;
                        var top = stack.FirstOrDefault(w => w.Contains(tx, ty));
                        if (top is null || !top.IsTarget)
                        {
                            var msg = OffTargetMessage(TargetApp!, top);
                            return new ExecOutcome(false, msg.Error, "none", Planned: planned, Cursor: cursor, LocalNote: msg.LocalNote);
                        }
                    }
                }
                var t = Clock.Now();
                try
                {
                    PostAll(planned, PostTarget.System);
                }
                catch (Exception ex)
                {
                    return new ExecOutcome(false, ex.Message, "hid-events", Planned: planned, Cursor: cursor);
                }
                return new ExecOutcome(true, Via: planned.Count == 0 ? "noop" : "hid-events", PostedAt: t, Planned: planned, Cursor: cursor);
            }
            case InputMode.Background:
                return ExecuteBackground(cmd, planned, cursor);
            default:
                return new ExecOutcome(false, "mode_unavailable", "none");
        }
    }

    private static (string Error, string? LocalNote) OffTargetMessage(string app, StackedWindow? blocker)
    {
        if (blocker is null)
        {
            return ($"off_target_window: that point is not on a visible part of {app}'s windows (a gap or the border around them); aim inside a visible part of the app", null);
        }
        var note = string.IsNullOrWhiteSpace(blocker.Owner) ? "Blocked by another window" : $"Blocked by {blocker.Owner}";
        return ("off_target_window: blocked by another app's window", note);
    }

    private void SyncHeldFrom(HeldState source)
    {
        Held.KeysList.Clear();
        Held.KeysList.AddRange(source.KeysList);
        Held.Button = source.Button;
    }

    private void PostAll(List<OSEvent> evs, PostTarget target)
    {
        try
        {
            foreach (var e in evs)
            {
                Poster.Post(e, target);
                if (e.Kind != OSEventKind.Sleep) PostedCount++;
                switch (e.Kind)
                {
                    case OSEventKind.KeyDown:
                        if (e.Key is not null && !Held.KeysList.Contains(e.Key)) Held.KeysList.Add(e.Key);
                        break;
                    case OSEventKind.KeyUp:
                        if (e.Key is not null) Held.KeysList.RemoveAll(k => k == e.Key);
                        break;
                    case OSEventKind.MouseDown:
                        Held.Button = e.Button;
                        break;
                    case OSEventKind.MouseUp:
                        Held.Button = null;
                        break;
                }
            }
        }
        catch
        {
            ReleaseAll();
            throw;
        }
    }

    private ExecOutcome ExecuteBackground(Command cmd, List<OSEvent> planned, PointD? cursor)
    {
        ExecOutcome Fail(string why) => new(false, why, "none", Planned: planned, Cursor: cursor);

        switch (cmd)
        {
            case Command.Say:
            case Command.Done:
            case Command.Note:
            case Command.TaskAdd:
            case Command.TaskActivate:
            case Command.TaskDone:
                return new ExecOutcome(true, Via: "noop", PostedAt: Clock.Now(), Planned: planned);
            case Command.Wait(var ms):
                if (ms > 0) Thread.Sleep(ms);
                return new ExecOutcome(true, Via: "noop", PostedAt: Clock.Now(), Planned: planned);
            case Command.Inspect:
            {
                if (cursor is not PointD cp) return Fail("no_target_app");
                var inspectPid = ResolveTargetPid(cp);
                if (inspectPid is not int ipid) return Fail("no_target_app");
                var obs = UiaService.InspectAt(ipid, cp.X, cp.Y);
                return new ExecOutcome(true, Via: "ax-read", PostedAt: Clock.Now(), Observed: obs, Planned: planned, Cursor: cursor);
            }
        }

        var resolvedPid = ResolveTargetPid(cursor);
        if (resolvedPid is not int pid) return Fail("no_target_app");
        if (!Held.IsEmpty && LastPid != pid)
        {
            ReleaseAll();
            return Fail("target_changed");
        }
        LastPid = pid;

        if (PreferAx)
        {
            UiaOutcome? axOut = cmd switch
            {
                Command.Click(_, _, MouseButton.Left, 1) when cursor is PointD cp => UiaService.TryClick(pid, cp.X, cp.Y),
                Command.TypeText(var text) => UiaService.TryType(pid, text, _lastFocused),
                Command.Press(var keys) when keys.Count == 1 => UiaService.TryPress(pid, keys[0]),
                _ => null,
            };
            if (axOut is not null)
            {
                if (axOut.FocusedElement is not null) _lastFocused = axOut.FocusedElement;
                return new ExecOutcome(true, Via: axOut.Via, PostedAt: Clock.Now(), Observed: axOut.Observed, Planned: planned, Cursor: cursor);
            }
        }

        var t = Clock.Now();
        try
        {
            PostAll(planned, PostTarget.Process(pid));
        }
        catch (Exception ex)
        {
            return Fail(ex.Message);
        }
        return new ExecOutcome(
            true,
            Via: planned.Count == 0 ? "noop" : "pid-events",
            PostedAt: t,
            Observed: new Dictionary<string, string> { ["pid"] = pid.ToString() },
            Planned: planned,
            Cursor: cursor);
    }

    public List<string> ReleaseAll()
    {
        var names = Held.Names;
        if (names.Count == 0) return [];
        var evs = EventPlanner.ReleaseAll(Held);
        switch (Mode)
        {
            case InputMode.DryRun:
                break;
            case InputMode.Drive:
                foreach (var e in evs) { try { Poster.Post(e, PostTarget.System); } catch { } }
                break;
            case InputMode.Background:
                if (LastPid is int pid)
                {
                    foreach (var e in evs) { try { Poster.Post(e, PostTarget.Process(pid)); } catch { } }
                }
                break;
        }
        return names;
    }
}
