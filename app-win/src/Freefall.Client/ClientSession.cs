using System.Text.Json.Nodes;
using Freefall.Core;

namespace Freefall.Client;

public interface IOverlaySink
{
    void SetLabel(string label, string? detail = null);
    void SetState(string state, string? text = null);
    void ShowError(string message);
    void Say(string text);
    void Transcript(string text);
    void RequestConfirm(string id, string summary, double countdownSeconds);
    void AnswerConfirm(bool approved);
    void DrawInk(string shape, double x, double y, double w, double h, int ttlMs, string? text = null);
    void FlyTo(PointD globalTarget, Action onLanded);
    bool VisibleToCapture { get; }
    Action? OnStopRequested { get; set; }
    Action<string, bool>? OnConfirmDecision { get; set; }
}

public sealed class SessionConfig
{
    public Uri BrainUrl { get; set; } = new(FreefallConstants.DefaultBrainUrl);
    public InputMode Mode { get; set; } = InputMode.DryRun;
    public bool DriveConsent { get; set; }
    public string? TargetApp { get; set; }
    public CaptureOptions Capture { get; set; } = new();
    public bool CaptureEnabled { get; set; } = true;
    public bool? AutoConfirm { get; set; }
    public double StaleMs { get; set; } = 1500;
    public bool FlyBeforeActing { get; set; } = true;
    public bool? InterruptOnUserInput { get; set; }
    public bool InterruptsOnInput => InterruptOnUserInput ?? (Mode != InputMode.Background);
    public bool SpeakLive { get; set; }
    public bool InstallInputHook { get; set; } = true;
    public TalkHotkey TalkHotkey { get; set; } = TalkHotkey.CtrlSpace;
}

public sealed class SessionEvents
{
    public Action<string> Log { get; set; } = _ => { };
    public Action<SessionCreated> Connected { get; set; } = _ => { };
    public Action<string> Disconnected { get; set; } = _ => { };
    public Action<LabelUpdated> Label { get; set; } = _ => { };
    public Action<TaskUpdated> Task { get; set; } = _ => { };
    public Action<ClockReport> Clock { get; set; } = _ => { };
    public Action<string> Say { get; set; } = _ => { };
    public Action<ErrorEvent> Error { get; set; } = _ => { };
    public Action<WireCommand, ExecOutcome> CommandDone { get; set; } = (_, _) => { };
    public Action<SafetyEvent, bool> Safety { get; set; } = (_, _) => { };
    public Action<CapturedFrame> Frame { get; set; } = _ => { };
    public Action<LiveState> LiveState { get; set; } = _ => { };
    public Action<LiveTranscript> LiveTranscript { get; set; } = _ => { };
    public Action<LiveActivity> LiveActivity { get; set; } = _ => { };
    public Action<AxQuery, int, double> AxQuery { get; set; } = (_, _, _) => { };
    public Action<ConfirmRequest> ConfirmRequested { get; set; } = _ => { };
    public Action TalkDown { get; set; } = () => { };
    public Action TalkUp { get; set; } = () => { };
}

public sealed class ClientSession : IDisposable
{
    public SessionConfig Config { get; }
    public SessionEvents Events { get; } = new();
    public SessionClock Clock { get; } = new();
    public Executor Executor { get; }
    public BrainConnection Connection { get; }
    public IOverlaySink? Overlay { get; }

    public string? SessionId { get; private set; }
    public bool Busy { get; private set; }
    public bool Stopped { get; private set; }
    public LiveState? Live { get; private set; }

    private readonly Executor _simulation;
    private readonly FrameHistory _history;
    private readonly Dictionary<uint, Mapping> _frames = [];
    private Mapping? _latest;
    private readonly List<WireCommand> _queue = [];
    private WireCommand? _inFlight;
    private Guid _generation = Guid.NewGuid();
    private readonly object _stateLock = new();
    private readonly object _execLock = new();
    private readonly object _axLock = new();

    private ScreenCapturer? _capturer;
    private InputHook? _hook;
    private readonly VoicePlayer _voice = new();
    private ClientState? _lastState;
    private System.Threading.Timer? _stateTimer;
    private volatile bool _closed;

    public ClientSession(SessionConfig config, IOverlaySink? overlay = null)
    {
        Config = config;
        Overlay = overlay;
        Executor = new Executor(config.Mode, config.TargetApp, clock: Clock);
        _simulation = new Executor(InputMode.DryRun, clock: Clock);
        Connection = new BrainConnection(config.BrainUrl);
        _history = new FrameHistory(config.StaleMs);
        AppDomain.CurrentDomain.ProcessExit += OnProcessExit;
    }

    private Executor? BackendFor(WireCommand cmd)
    {
        if (Stopped) return null;
        if (cmd.Mode == InputMode.DryRun.ToWire()) return _simulation;
        if (cmd.Mode != Config.Mode.ToWire()) return null;
        if (Config.Mode == InputMode.Drive && !Config.DriveConsent) return null;
        return Executor;
    }

    public void Start()
    {
        Connection.OnOpen += Opened;
        Connection.OnEvent += HandleEnvelope;
        Connection.OnMedia += m =>
        {
            if (m.Kind == MediaKind.Voice && Config.SpeakLive && !Stopped)
            {
                _voice.Play(m.Payload);
            }
        };
        Connection.OnClose += why =>
        {
            Events.Disconnected(why);
            Close();
        };

        if (Config.InstallInputHook)
        {
            var hook = new InputHook(Clock)
            {
                Hotkey = Config.TalkHotkey,
                IsAgentBusy = () => Config.InterruptsOnInput && (Busy || !Executor.Held.IsEmpty),
            };
            hook.OnDecision += d => Task.Run(() => HandleUserInput(d));
            hook.OnTalkDown += () => Events.TalkDown();
            hook.OnTalkUp += () => Events.TalkUp();
            hook.OnConfirmShortcut += ok => Overlay?.AnswerConfirm(ok);
            if (!hook.Start())
            {
                Events.Log("global input hook unavailable on this thread; hotkey / takeover detection off");
            }
            else
            {
                _hook = hook;
            }
        }

        if (Overlay is not null)
        {
            Overlay.OnStopRequested = UserStop;
            Overlay.OnConfirmDecision = (id, ok) => Send(EventType.ConfirmReply, new ConfirmReply(id, ok));
        }

        Connection.Connect();
    }

    public void Close()
    {
        if (_closed) return;
        _closed = true;
        Stopped = true;
        AppDomain.CurrentDomain.ProcessExit -= OnProcessExit;
        Halt(null);
        _stateTimer?.Dispose();
        _stateTimer = null;
        _capturer?.Stop();
        _capturer?.Dispose();
        _capturer = null;
        _hook?.Stop();
        _hook?.Dispose();
        _hook = null;
        _voice.Stop();
        Connection.Close();
    }

    private void OnProcessExit(object? sender, EventArgs e)
    {
        try { Executor.ReleaseAll(); } catch { }
    }

    private void Opened()
    {
        var displays = Displays.All().Select(Displays.Info).ToList();
        var create = SessionCreate.Build(displays, Config.Mode, Executor.InputBackend, Config.DriveConsent, Config.TargetApp);
        Connection.Send(Envelope.Create(EventType.SessionCreate, Clock.Now(), create));
        Events.Log($"connected to brain, mode {Config.Mode.ToWire()}");
        if (Config.CaptureEnabled)
        {
            StartCapture();
        }
        _stateTimer = new System.Threading.Timer(_ => PublishState(), null, 500, 500);
    }

    private void StartCapture()
    {
        var opts = new CaptureOptions
        {
            Fps = Config.Capture.Fps,
            MaxEdge = Config.Capture.MaxEdge,
            JpegQuality = Config.Capture.JpegQuality,
            ChangeThreshold = Config.Capture.ChangeThreshold,
            HeartbeatSeconds = Config.Capture.HeartbeatSeconds,
            TargetApp = Config.Capture.TargetApp ?? Config.TargetApp,
            IncludeOwnWindows = Config.Capture.IncludeOwnWindows,
            DisplayId = Config.Capture.DisplayId,
        };
        var cap = new ScreenCapturer(opts, Clock, SendFrame);
        cap.OnLog += m => Events.Log(m);
        cap.OnError += e => Events.Log(e);
        _capturer = cap;
        cap.Start();
    }

    public void UpdateTalkHotkey(TalkHotkey hotkey)
    {
        Config.TalkHotkey = hotkey;
        if (_hook is not null) _hook.Hotkey = hotkey;
    }

    public void ResumeInput()
    {
        Stopped = false;
        _hook?.ResetKillSwitch();
    }

    public void SendText(string text)
    {
        ResumeInput();
        Send(EventType.InputTextAppend, new JsonObject { ["text"] = text });
    }

    public void SendAudio(byte[] pcm16, uint seq)
    {
        Connection.Send(new MediaFrame(MediaKind.Pcm16, Clock.Now(), seq, pcm16));
    }

    public void EndAudio()
    {
        Connection.Send(Envelope.Create(EventType.InputAudioEnd, Clock.Now(), new JsonObject(), SessionId));
    }

    public void TaskAction(string eventType, string taskId)
    {
        Send(eventType, new JsonObject { ["task_id"] = taskId });
    }

    public void StartLive(string? provider = null)
    {
        ResumeInput();
        Send(EventType.LiveStart, new LiveStart(provider));
    }

    public void StopLive()
    {
        Send(EventType.LiveStop, new JsonObject());
        _voice.Flush();
    }

    private void Send<T>(string type, T payload) =>
        Connection.Send(Envelope.Create(type, Clock.Now(), payload, SessionId));

    private void Send(string type, JsonObject payload) =>
        Connection.Send(Envelope.Create(type, Clock.Now(), payload, SessionId));

    private void SendFrame(CapturedFrame f)
    {
        if (!Connection.IsOpen) return;
        Connection.Send(new MediaFrame(MediaKind.Jpeg, f.Ts, f.Seq, f.Jpeg));
        Send(EventType.MediaFrameMeta, f.Meta);
        lock (_stateLock)
        {
            _history.Record(f.Seq, f.Ts, f.ChangedRect);
            _frames[f.Seq] = f.Mapping;
            if (_frames.Count > 64)
            {
                var oldest = _frames.Keys.Min();
                _frames.Remove(oldest);
            }
            _latest = f.Mapping;
        }
        Events.Frame(f);
    }

    private void PublishState()
    {
        if (!Connection.IsOpen || Busy) return;
        var ownPid = Environment.ProcessId;
        var fg = WindowFinder.FrontmostApp(ownPid);
        var ptr = Displays.Pointer();

        string? frontName;
        if (!string.IsNullOrWhiteSpace(Config.TargetApp))
        {
            int? targetPid = _capturer?.Bound?.Pid;
            if (targetPid is null)
            {
                using var p = WindowFinder.FindProcess(Config.TargetApp);
                targetPid = p?.Id;
            }
            frontName = fg is not null && targetPid is int tpid && fg.Value.Pid == tpid ? fg.Value.Name : null;
        }
        else
        {
            frontName = fg?.Name;
        }

        List<string> held;
        lock (_execLock) { held = Executor.Held.Names; }

        var exact = new ClientState(
            held,
            frontName,
            new ClientPoint(Math.Round(ptr.X), Math.Round(ptr.Y)),
            null,
            Config.DriveConsent);

        var coarse = exact with
        {
            Pointer = new ClientPoint(Math.Round(ptr.X / 50.0) * 50.0, Math.Round(ptr.Y / 50.0) * 50.0),
        };
        if (coarse == _lastState) return;
        _lastState = coarse;
        Send(EventType.ClientState, exact);
    }

    private void HandleEnvelope(Envelope env)
    {
        switch (env.Type)
        {
            case EventType.SessionCreated:
                if (env.Payload<SessionCreated>() is { } created)
                {
                    SessionId = created.Session;
                    Events.Connected(created);
                }
                break;
            case EventType.LabelUpdated:
                if (env.Payload<LabelUpdated>() is { } lbl)
                {
                    if (lbl.Label is "Paused" or "Listening") Halt(null);
                    Overlay?.SetLabel(lbl.Label, lbl.Detail);
                    Events.Label(lbl);
                }
                break;
            case EventType.Commands:
                if (env.Payload<CommandsEvent>() is { } cmds)
                {
                    lock (_stateLock)
                    {
                        foreach (var c in cmds.Cmds)
                        {
                            _queue.Add(c.FrameSeq is null ? c with { FrameSeq = cmds.FrameSeq } : c);
                        }
                    }
                    Pump();
                }
                break;
            case EventType.SafetyStarted:
            case EventType.SafetyFinished:
                if (env.Payload<SafetyEvent>() is { } saf)
                {
                    Events.Safety(saf, env.Type == EventType.SafetyFinished);
                    if (saf.Outcome == "block")
                    {
                        var reason = string.IsNullOrEmpty(saf.Reason)
                            ? "Blocked for safety"
                            : saf.Reason.Length > 40 ? saf.Reason[..40] : saf.Reason;
                        Overlay?.ShowError(reason);
                    }
                }
                break;
            case EventType.ConfirmRequest:
                if (env.Payload<ConfirmRequest>() is { } req)
                {
                    Events.ConfirmRequested(req);
                    if (Overlay is not null)
                    {
                        Overlay.RequestConfirm(req.ConfirmId, req.Summary, Math.Min(req.CountdownS, 10));
                    }
                    else
                    {
                        var ok = Config.AutoConfirm ?? false;
                        Events.Log($"confirmation {(ok ? "approved" : "denied")} by auto-confirm policy");
                        Send(EventType.ConfirmReply, new ConfirmReply(req.ConfirmId, ok));
                    }
                }
                break;
            case EventType.InkDraw:
                if (env.Payload<InkDraw>() is { } ink)
                {
                    HandleInk(ink);
                }
                break;
            case EventType.Say:
                if (env.Payload<SayEvent>() is { } say)
                {
                    Overlay?.Say(say.Text);
                    Events.Say(say.Text);
                }
                break;
            case EventType.TaskUpdated:
                if (env.Payload<TaskUpdated>() is { } task)
                {
                    if (task.State == "done")
                    {
                        Overlay?.SetState("Done");
                    }
                    Events.Task(task);
                }
                break;
            case EventType.AxQuery:
                if (env.Payload<AxQuery>() is { } q)
                {
                    AnswerAx(q);
                }
                break;
            case EventType.LiveState:
                if (env.Payload<LiveState>() is { } ls)
                {
                    Live = ls.On ? ls : null;
                    if (!ls.On) _voice.Flush();
                    Overlay?.SetState(ls.On ? "Listening" : "Idle");
                    if (!string.IsNullOrEmpty(ls.Error)) Overlay?.ShowError(ls.Error);
                    Events.LiveState(ls);
                }
                break;
            case EventType.LiveTranscript:
                if (env.Payload<LiveTranscript>() is { } lt)
                {
                    if (lt.Role == "user") Overlay?.Transcript(lt.Text);
                    else Overlay?.Say(lt.Text);
                    Events.LiveTranscript(lt);
                }
                break;
            case EventType.LiveActivity:
                if (env.Payload<LiveActivity>() is { } la)
                {
                    if (la.Interrupted == true) _voice.Flush();
                    if (la.Who == "user" && la.Active && !Busy) Overlay?.SetState("Listening");
                    Events.LiveActivity(la);
                }
                break;
            case EventType.ClockReport:
                if (env.Payload<ClockReport>() is { } cr) Events.Clock(cr);
                break;
            case EventType.Error:
                if (env.Payload<ErrorEvent>() is { } err)
                {
                    Overlay?.ShowError(err.Message);
                    Events.Error(err);
                }
                break;
            default:
                Events.Log($"unhandled event {env.Type}");
                break;
        }
    }

    private void AnswerAx(AxQuery q)
    {
        var target = Config.TargetApp ?? q.App;
        var bound = !string.IsNullOrWhiteSpace(Config.TargetApp) ? _capturer?.Bound : null;
        Mapping? mapping;
        lock (_stateLock) { mapping = _latest; }

        Task.Run(() =>
        {
            var t0 = DateTime.UtcNow;
            AxResult res;
            lock (_axLock)
            {
                res = UiaService.QueryElements(target, bound, mapping, q.QueryId);
            }
            var ms = (DateTime.UtcNow - t0).TotalMilliseconds;
            Send(EventType.AxResult, res);
            Events.AxQuery(q, res.Elements.Count, ms);
        });
    }

    private void HandleInk(InkDraw i)
    {
        if (Overlay is null) return;
        Mapping? m;
        lock (_stateLock) { m = _latest; }
        if (m is null) return;

        static double Num(JsonObject p, string k, double def) =>
            p[k] is JsonValue v && v.TryGetValue<double>(out var d) ? d : def;

        var x = Num(i.Params, "x", 0);
        var y = Num(i.Params, "y", 0);
        var r = Num(i.Params, "r", 10);
        var w = i.Params.ContainsKey("w") ? Num(i.Params, "w", 40) : (i.Params.ContainsKey("r") ? r * 2 : 40);
        var h = i.Params.ContainsKey("h") ? Num(i.Params, "h", w) : w;
        var a = m.ToGlobal(x, y);
        var b = m.ToGlobal(x + w, y + h);
        var text = i.Params["text"] is JsonValue tv && tv.TryGetValue<string>(out var ts) ? ts : null;
        Overlay.DrawInk(i.Shape, a.X, a.Y, b.X - a.X, b.Y - a.Y, i.TtlMs ?? 1200, text);
    }

    private void Pump()
    {
        WireCommand cmd;
        Guid ticket;
        Mapping? mapping;
        bool isStale;
        Command? parsedCmd;
        string? rejectReason = null;

        lock (_stateLock)
        {
            if (_inFlight is not null || _queue.Count == 0) return;
            cmd = _queue[0];
            _queue.RemoveAt(0);
            _inFlight = cmd;
            Busy = true;
            ticket = _generation;
            mapping = cmd.FrameSeq is uint fseq && _frames.TryGetValue(fseq, out var fm) ? fm : _latest;

            var parsed = CommandParser.Parse(cmd.Line, mapping?.SafeShotW, mapping?.SafeShotH);
            parsedCmd = parsed?.Command;
            rejectReason = parsed?.RejectedReason ?? "unparsed";
            isStale = parsedCmd?.Point is (var px, var py)
                && _history.IsStale(cmd.FrameSeq, Clock.Now(), (px, py));
        }

        var backend = BackendFor(cmd);
        if (backend is null)
        {
            Finish(cmd, new ExecOutcome(false, "mode_unavailable", "none"));
            return;
        }
        if (parsedCmd is null)
        {
            Finish(cmd, new ExecOutcome(false, $"bad_command: {rejectReason}", "none"));
            return;
        }
        if (isStale)
        {
            Finish(cmd, new ExecOutcome(false, "stale_target", "none"));
            return;
        }

        if (parsedCmd is Command.Wait(var ms))
        {
            _ = Task.Delay(ms).ContinueWith(_ =>
            {
                lock (_stateLock)
                {
                    if (_generation != ticket) return;
                }
                Finish(cmd, new ExecOutcome(true, Via: "noop", PostedAt: Clock.Now()));
            });
            return;
        }

        PointD? target = null;
        if (parsedCmd.Point is (var tx, var ty) && mapping is not null)
        {
            var g = mapping.ToGlobal(tx, ty);
            target = new PointD(g.X, g.Y);
        }

        void ExecuteAction()
        {
            Task.Run(() =>
            {
                lock (_stateLock)
                {
                    if (_generation != ticket) return;
                }
                ExecOutcome outcome;
                lock (_execLock)
                {
                    outcome = backend.Execute(parsedCmd, mapping);
                }
                lock (_stateLock)
                {
                    if (_generation != ticket) return;
                }
                Finish(cmd, outcome);
            });
        }

        if (Overlay is not null && target is PointD gTarget && Config.FlyBeforeActing)
        {
            Overlay.FlyTo(gTarget, ExecuteAction);
        }
        else
        {
            ExecuteAction();
        }
    }

    private void Finish(WireCommand cmd, ExecOutcome outcome)
    {
        lock (_stateLock)
        {
            if (_inFlight?.CmdId != cmd.CmdId) return;
            _inFlight = null;
            Busy = _queue.Count > 0;
        }

        var obs = outcome.ObservedJson();
        if (outcome.Planned is { Count: > 0 } && Config.Mode == InputMode.DryRun)
        {
            var arr = new JsonArray();
            foreach (var e in outcome.Planned.Take(12))
            {
                arr.Add(e.Describe());
            }
            obs["planned"] = arr;
        }

        var res = new CommandResult(cmd.CmdId, outcome.Ok, outcome.PostedAt ?? Clock.Now(), outcome.Error, obs);
        Send(EventType.CommandResults, new CommandResults([res]));

        if (!string.IsNullOrEmpty(outcome.LocalNote))
        {
            Events.Log($"cmd {cmd.CmdId}: {outcome.LocalNote}");
            Overlay?.ShowError(Overlay.VisibleToCapture ? "Blocked by another app" : outcome.LocalNote);
        }
        Events.CommandDone(cmd, outcome);

        bool hasMore;
        lock (_stateLock) { hasMore = _queue.Count > 0; }
        if (hasMore)
        {
            Pump();
        }
    }

    private void HandleUserInput(InputDecision decision)
    {
        switch (decision)
        {
            case InputDecision.Ignore:
                return;
            case InputDecision.Interrupt:
                Halt(NackScope.UserInput);
                break;
            case InputDecision.KillAll:
                Halt(NackScope.Escape);
                Stopped = true;
                Overlay?.SetState("Paused", "Stopped");
                break;
        }
    }

    public void UserStop()
    {
        Stopped = true;
        Halt(NackScope.Escape);
    }

    private void Halt(string? nackScope)
    {
        List<string> ids;
        lock (_stateLock)
        {
            ids = new List<string>();
            if (_inFlight is not null) ids.Add(_inFlight.CmdId);
            ids.AddRange(_queue.Select(c => c.CmdId));
            _queue.Clear();
            _inFlight = null;
            Busy = false;
            _generation = Guid.NewGuid();
        }

        if (nackScope == NackScope.Escape)
        {
            _voice.Flush();
        }

        List<string> released;
        lock (_execLock)
        {
            _simulation.ReleaseAll();
            released = Executor.ReleaseAll();
        }

        if (nackScope is null) return;
        if (ids.Count > 0 || nackScope == NackScope.Escape || released.Count > 0)
        {
            Send(EventType.InputNack, new InputNack(nackScope, ids, released));
            Events.Log($"nack {nackScope} cmds=[{string.Join(",", ids)}] released=[{string.Join(",", released)}]");
        }
    }

    public void Dispose() => Close();
}
