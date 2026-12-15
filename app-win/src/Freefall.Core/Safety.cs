using System.Diagnostics;

namespace Freefall.Core;

public sealed class SessionClock
{
    private readonly long _startTicks;
    private readonly Func<long> _timestampProvider;

    public SessionClock(Func<long>? timestampProvider = null)
    {
        _timestampProvider = timestampProvider ?? Stopwatch.GetTimestamp;
        _startTicks = _timestampProvider();
    }

    public double Now() => (_timestampProvider() - _startTicks) / (double)Stopwatch.Frequency;
    public double MsSince(double t) => (Now() - t) * 1000.0;
}

public struct KillSwitch
{
    public double Window { get; set; }
    public double? LastEscape { get; private set; }
    public string? Reason { get; private set; }
    public readonly bool Stopped => Reason is not null;

    public KillSwitch(double window = 1.0)
    {
        Window = window;
    }

    public bool OnEscape(double atSeconds)
    {
        if (LastEscape is double last && atSeconds - last >= 0 && atSeconds - last <= Window)
        {
            Trigger("Esc pressed twice");
            LastEscape = null;
            return true;
        }
        LastEscape = atSeconds;
        return false;
    }

    public void Trigger(string why) => Reason ??= why;

    public void Reset()
    {
        Reason = null;
        LastEscape = null;
    }
}

public enum ObservedInputKind
{
    KeyDown,
    KeyUp,
    FlagsChanged,
    MouseDown,
    MouseUp,
    MouseMove,
    MouseDrag,
    Scroll,
}

public readonly record struct ObservedInput(
    ObservedInputKind Kind,
    ushort? KeyCode = null,
    long UserData = 0,
    double Time = 0
)
{
    public bool IsOurs => UserData == FreefallConstants.EventTag;
}

public enum InputDecision
{
    Ignore,
    Interrupt,
    KillAll,
}

public sealed class InputArbiter
{
    private KillSwitch _killSwitch = new(1.0);
    private readonly List<double> _moves = [];

    public int MoveThreshold { get; set; } = 3;
    public double MoveWindow { get; set; } = 0.25;
    public double? LastUserInput { get; private set; }
    public bool Killed => _killSwitch.Stopped;

    public void ResetKillSwitch() => _killSwitch.Reset();

    public InputDecision Observe(ObservedInput e, bool agentBusy)
    {
        if (e.IsOurs)
        {
            return InputDecision.Ignore;
        }
        if (e.Kind == ObservedInputKind.KeyDown && e.KeyCode == Keys.EscapeVirtualKey)
        {
            LastUserInput = e.Time;
            if (_killSwitch.OnEscape(e.Time))
            {
                return InputDecision.KillAll;
            }
            return agentBusy ? InputDecision.Interrupt : InputDecision.Ignore;
        }
        LastUserInput = e.Time;
        if (!agentBusy)
        {
            return InputDecision.Ignore;
        }
        switch (e.Kind)
        {
            case ObservedInputKind.KeyDown:
            case ObservedInputKind.MouseDown:
            case ObservedInputKind.Scroll:
            case ObservedInputKind.MouseDrag:
            case ObservedInputKind.FlagsChanged:
                return InputDecision.Interrupt;
            case ObservedInputKind.MouseMove:
                _moves.RemoveAll(t => e.Time - t > MoveWindow);
                _moves.Add(e.Time);
                return _moves.Count >= MoveThreshold ? InputDecision.Interrupt : InputDecision.Ignore;
            case ObservedInputKind.KeyUp:
            case ObservedInputKind.MouseUp:
            default:
                return InputDecision.Ignore;
        }
    }

    public double IdleFor(double now) => LastUserInput.HasValue ? now - LastUserInput.Value : double.PositiveInfinity;
}

public sealed class FrameHistory
{
    public sealed record Entry(uint Seq, double Ts, int[]? ChangedRect);

    private readonly List<Entry> _entries = [];

    public double StaleMs { get; set; }
    public int Capacity { get; set; }
    public IReadOnlyList<Entry> Entries => _entries;
    public Entry? Latest => _entries.Count > 0 ? _entries[^1] : null;

    public FrameHistory(double staleMs = 1500, int capacity = 64)
    {
        StaleMs = staleMs;
        Capacity = capacity;
    }

    public void Record(uint seq, double ts, int[]? changedRect)
    {
        _entries.Add(new Entry(seq, ts, changedRect));
        if (_entries.Count > Capacity)
        {
            _entries.RemoveRange(0, _entries.Count - Capacity);
        }
    }

    public bool IsStale(uint? seq, double now, (int X, int Y)? point = null, int radius = 48)
    {
        if (seq is not uint targetSeq)
        {
            return false;
        }
        var baseEntry = _entries.FirstOrDefault(e => e.Seq == targetSeq);
        if (baseEntry is null)
        {
            return false;
        }
        if ((now - baseEntry.Ts) * 1000.0 <= StaleMs)
        {
            return false;
        }
        var later = _entries.Where(e => e.Seq > targetSeq).ToList();
        if (later.Count == 0)
        {
            return false;
        }
        if (point is not (var px, var py))
        {
            return true;
        }
        foreach (var e in later)
        {
            if (e.ChangedRect is null)
            {
                return true;
            }
            if (e.ChangedRect.Length == 0)
            {
                continue;
            }
            if (e.ChangedRect.Length != 4)
            {
                return true;
            }
            var r = e.ChangedRect;
            var hit = px + radius >= r[0] && px - radius <= r[0] + r[2]
                && py + radius >= r[1] && py - radius <= r[1] + r[3];
            if (hit)
            {
                return true;
            }
        }
        return false;
    }
}
