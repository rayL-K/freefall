using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Windows.Threading;
using Freefall.App.Overlay;
using Freefall.App.Services;
using Freefall.App.Theme;
using Freefall.Client;
using Freefall.Core;
using Freefall.Core.Localization;
using WpfApp = System.Windows.Application;

namespace Freefall.App.ViewModels;

public enum ConnectionStatus
{
    Off,
    Connecting,
    Connected,
    Unreachable,
}

public enum DemoRunState
{
    Idle,
    Running,
    Done,
    Failed,
}

public sealed class AppState : INotifyPropertyChanged, IDisposable
{
    private readonly Dispatcher _dispatcher;
    private readonly AppSettingsData _settings;
    private readonly BrainProcess _brain = new();
    private readonly MicStreamer _mic = new();
    private readonly List<string> _pendingText = [];
    private readonly Dictionary<string, DateTime> _confirmStarted = [];

    private InputMode? _forcedMode;
    private ClientSession? _session;
    private uint _audioSeq;
    private string _demoSaid = "";
    private string? _demoTaskId;

    private ConnectionStatus _status = ConnectionStatus.Off;
    private BuddyState _label = BuddyState.Idle;
    private string _draft = "";
    private bool _listening;
    private bool _live;
    private string? _liveDetail;
    private string? _brainNote;
    private DemoRunState _demoState = DemoRunState.Idle;
    private int _demoPlanned;
    private string _demoResultText = "";

    public OverlayController Overlay { get; }
    public ObservableCollection<TaskRecord> Tasks { get; } = [];

    public event PropertyChangedEventHandler? PropertyChanged;
    public event Action? StateChanged;

    public AppState(OverlayController? overlay = null, bool loadPersistence = true)
    {
        _dispatcher = WpfApp.Current?.Dispatcher ?? Dispatcher.CurrentDispatcher;
        Overlay = overlay ?? new OverlayController(_dispatcher);
        _settings = loadPersistence ? SettingsStore.Load() : new AppSettingsData();
        if (loadPersistence)
        {
            foreach (var t in HistoryStore.Load())
            {
                Tasks.Add(t);
            }
        }
        Overlay.Model.Visible = _settings.ShowBuddy;
        Overlay.Model.FollowPointer = _settings.FollowCursor;
        if (!_settings.FollowCursor)
        {
            Overlay.Model.SnapToDock();
        }

        _mic.OnLevel += lv => _dispatcher.BeginInvoke(() => Overlay.Model.SetMicLevel(lv));
        _mic.OnChunk += chunk =>
        {
            if (!_listening && !_live) return;
            var seq = Interlocked.Increment(ref _audioSeq);
            _session?.SendAudio(chunk, seq);
        };
    }

    public InputMode Mode
    {
        get => InputModeExtensions.ParseWire(_settings.Mode, InputMode.Background);
        set
        {
            var prev = Mode;
            if (prev == value) return;
            _settings.Mode = value.ToWire();
            SaveSettings();
            OnPropertyChanged();
            OnPropertyChanged(nameof(ModeNote));
            if (_session is not null)
            {
                _session.Close();
                _session = null;
                Status = ConnectionStatus.Off;
            }
            NotifyStateChanged();
        }
    }

    public string BrainUrl
    {
        get => _settings.BrainUrl;
        set
        {
            if (_settings.BrainUrl == value) return;
            _settings.BrainUrl = value;
            SaveSettings();
            OnPropertyChanged();
        }
    }

    public string Provider
    {
        get => _settings.Provider;
        set
        {
            if (_settings.Provider == value) return;
            _settings.Provider = value;
            SaveSettings();
            OnPropertyChanged();
            OnPropertyChanged(nameof(ProviderSpec));
            OnPropertyChanged(nameof(ModeNote));
        }
    }

    public string Model
    {
        get => _settings.Model;
        set
        {
            if (_settings.Model == value) return;
            _settings.Model = value;
            SaveSettings();
            OnPropertyChanged();
            OnPropertyChanged(nameof(ProviderSpec));
        }
    }

    public bool DriveConsent
    {
        get => _settings.DriveConsent;
        set
        {
            if (_settings.DriveConsent == value) return;
            _settings.DriveConsent = value;
            SaveSettings();
            OnPropertyChanged();
            if (!value && Mode == InputMode.Drive)
            {
                Mode = InputMode.Background;
            }
            NotifyStateChanged();
        }
    }

    public bool ConfirmRisky
    {
        get => _settings.ConfirmRisky;
        set { _settings.ConfirmRisky = value; SaveSettings(); OnPropertyChanged(); }
    }

    public int Countdown
    {
        get => _settings.Countdown;
        set { _settings.Countdown = Math.Clamp(value, 1, 10); SaveSettings(); OnPropertyChanged(); }
    }

    public bool ShowBuddy
    {
        get => _settings.ShowBuddy;
        set
        {
            _settings.ShowBuddy = value;
            Overlay.Model.Visible = value;
            SaveSettings();
            OnPropertyChanged();
        }
    }

    public bool FollowCursor
    {
        get => _settings.FollowCursor;
        set
        {
            _settings.FollowCursor = value;
            Overlay.Model.FollowPointer = value;
            SaveSettings();
            OnPropertyChanged();
        }
    }

    public bool LaunchAtStartup
    {
        get => StartupService.IsEnabled();
        set
        {
            StartupService.SetEnabled(value);
            OnPropertyChanged();
        }
    }

    public double Speed
    {
        get => _settings.Speed;
        set { _settings.Speed = Math.Clamp(value, 0, 1); SaveSettings(); OnPropertyChanged(); }
    }

    public bool LetModelSeeFreefall
    {
        get => _settings.LetModelSeeFreefall;
        set
        {
            _settings.LetModelSeeFreefall = value;
            Overlay.SetVisibleToCapture(value);
            SaveSettings();
            OnPropertyChanged();
        }
    }

    public bool Onboarded
    {
        get => _settings.Onboarded;
        set { _settings.Onboarded = value; SaveSettings(); OnPropertyChanged(); }
    }

    public bool AutoStartBrain
    {
        get => _settings.AutoStartBrain;
        set { _settings.AutoStartBrain = value; SaveSettings(); OnPropertyChanged(); }
    }

    public string LiveProvider
    {
        get => LiveProviders.ForApp(_settings.LiveProvider);
        set { _settings.LiveProvider = LiveProviders.ForApp(value); SaveSettings(); OnPropertyChanged(); }
    }

    public TalkHotkey TalkHotkey
    {
        get => TalkHotkeyExtensions.Parse(_settings.TalkHotkey);
        set
        {
            _settings.TalkHotkey = value.ToString();
            _session?.UpdateTalkHotkey(value);
            SaveSettings();
            OnPropertyChanged();
            OnPropertyChanged(nameof(TalkHotkeyLabel));
        }
    }

    public string TalkHotkeyLabel => TalkHotkey.Label();

    public AppThemeMode ThemeModeSetting
    {
        get => SettingsStore.ParseTheme(_settings.ThemeMode);
        set
        {
            _settings.ThemeMode = value.ToString();
            SaveSettings();
            ThemeManager.Apply(value);
            OnPropertyChanged();
            NotifyStateChanged();
        }
    }

    public AppLanguage LanguageSetting
    {
        get => SettingsStore.ParseLanguage(_settings.Language);
        set
        {
            var wire = LocalizationCatalog.ToSettingString(value);
            if (_settings.Language == wire && Loc.Setting == value) return;
            _settings.Language = wire;
            SaveSettings();
            Loc.Apply(value);
            OnPropertyChanged();
            OnPropertyChanged(nameof(StatusLabel));
            OnPropertyChanged(nameof(ModeNote));
            OnPropertyChanged(nameof(MissingKeyMessage));
            NotifyStateChanged();
        }
    }

    public ConnectionStatus Status
    {
        get => _status;
        set { _status = value; OnPropertyChanged(); OnPropertyChanged(nameof(StatusLabel)); NotifyStateChanged(); }
    }

    public BuddyState Label
    {
        get => _label;
        set { _label = value; OnPropertyChanged(); OnPropertyChanged(nameof(StatusLabel)); NotifyStateChanged(); }
    }

    public string Draft
    {
        get => _draft;
        set { _draft = value; OnPropertyChanged(); }
    }

    public bool Listening
    {
        get => _listening;
        set { _listening = value; OnPropertyChanged(); }
    }

    public bool Live
    {
        get => _live;
        set { _live = value; OnPropertyChanged(); NotifyStateChanged(); }
    }

    public string? LiveDetail
    {
        get => _liveDetail;
        set { _liveDetail = value; OnPropertyChanged(); }
    }

    public string? BrainNote
    {
        get => _brainNote;
        set { _brainNote = value; OnPropertyChanged(); }
    }

    public DemoRunState DemoState
    {
        get => _demoState;
        set { _demoState = value; OnPropertyChanged(); }
    }

    public int DemoPlanned
    {
        get => _demoPlanned;
        set { _demoPlanned = value; OnPropertyChanged(); }
    }

    public string DemoResultText
    {
        get => _demoResultText;
        set { _demoResultText = value; OnPropertyChanged(); }
    }

    public string ProviderSpec => BrainLaunch.Spec(Provider, Model);
    public InputMode EffectiveMode => BrainLaunch.EffectiveMode(_forcedMode ?? Mode, Provider, DriveConsent);

    public string ModeNote => BrainLaunch.Provider(Provider).Scripted
        ? Loc.T("Mode.DemoNote")
        : LocalizationCatalog.ModeNote(Loc.Current, Mode);

    public string StatusLabel => Status switch
    {
        ConnectionStatus.Off => Loc.T("Status.Off"),
        ConnectionStatus.Connecting => Loc.T("Status.Connecting"),
        ConnectionStatus.Unreachable => Loc.T("Status.Unreachable"),
        ConnectionStatus.Connected => Label == BuddyState.Idle ? Loc.T("Status.Ready") : Label.Word(),
        _ => Loc.T("Status.Ready"),
    };

    public TaskRecord? CurrentTask => Tasks.FirstOrDefault(t => t.State == "active");
    public IReadOnlyList<TaskRecord> RecentTasks => Tasks.Where(t => t.State != "active").Take(3).ToList();

    public string? MissingKeyMessage
    {
        get
        {
            var p = BrainLaunch.Provider(Provider);
            if (p.KeyAccount is not { } acc || CredentialStore.Has(acc)) return null;
            var displayName = LocalizationCatalog.ProviderDisplayName(Loc.Current, p.Name);
            return Loc.F("App.MissingKey", displayName);
        }
    }

    public Dictionary<string, string> ReadCredentialKeys()
    {
        var keys = new Dictionary<string, string>();
        foreach (var account in BrainLaunch.KeyAccounts)
        {
            var val = CredentialStore.Read(account);
            if (!string.IsNullOrEmpty(val))
            {
                keys[account] = val;
            }
        }
        return keys;
    }

    public void Connect()
    {
        _session?.Close();
        _session = null;
        Status = ConnectionStatus.Connecting;

        if (!AutoStartBrain || BrainLaunch.LocalEndpoint(BrainUrl) is null)
        {
            OpenSession();
            return;
        }

        BrainNote = _brain.Running ? null : Loc.T("Brain.Starting");
        var spec = ProviderSpec;
        var keys = ReadCredentialKeys();
        _brain.Language = Loc.Current;
        _ = _brain.EnsureAsync(BrainUrl, spec, keys).ContinueWith(t =>
        {
            _dispatcher.BeginInvoke(() =>
            {
                switch (t.Result)
                {
                    case BrainOutcome.Started:
                        BrainNote = null;
                        OpenSession();
                        break;
                    case BrainOutcome.AlreadyRunning:
                        BrainNote = _brain.Running ? null : Loc.F("Brain.AlreadyRunningAt", BrainUrl);
                        OpenSession();
                        break;
                    case BrainOutcome.Failed(var why):
                        BrainNote = why;
                        Status = ConnectionStatus.Unreachable;
                        FailPending(why);
                        break;
                }
            });
        });
    }

    public void BrainSettingsChanged()
    {
        if (!_brain.Running)
        {
            if (_session is not null) Connect();
            return;
        }
        Task.Run(() =>
        {
            _brain.Stop();
            _dispatcher.BeginInvoke(Connect);
        });
    }

    private void FailPending(string why)
    {
        _pendingText.Clear();
        if (DemoState == DemoRunState.Running)
        {
            DemoResultText = why;
            DemoState = DemoRunState.Failed;
            _forcedMode = null;
        }
    }

    private void OpenSession()
    {
        _session?.Close();
        if (!Uri.TryCreate(BrainUrl, UriKind.Absolute, out var uri))
        {
            BrainNote = Loc.T("Brain.InvalidUrl");
            Status = ConnectionStatus.Unreachable;
            return;
        }
        var cfg = new SessionConfig
        {
            BrainUrl = uri,
            Mode = EffectiveMode,
            DriveConsent = DriveConsent,
            SpeakLive = true,
            TalkHotkey = TalkHotkey,
        };
        cfg.Capture.IncludeOwnWindows = LetModelSeeFreefall;
        Overlay.SetVisibleToCapture(LetModelSeeFreefall);

        var s = new ClientSession(cfg, Overlay);
        s.Events.Connected = _ => _dispatcher.BeginInvoke(() =>
        {
            if (!ReferenceEquals(_session, s)) return;
            Status = ConnectionStatus.Connected;
            var queued = _pendingText.ToList();
            _pendingText.Clear();
            foreach (var q in queued) _session?.SendText(q);
            if (Live) s.StartLive(LiveProvider);
        });
        s.Events.Disconnected = why => _dispatcher.BeginInvoke(() =>
        {
            if (!ReferenceEquals(_session, s)) return;
            Status = ConnectionStatus.Unreachable;
            BrainNote ??= why;
            FailPending(why);
            if (Live) EndLive(notify: false);
        });
        s.Events.LiveState = ls => _dispatcher.BeginInvoke(() =>
        {
            if (!ReferenceEquals(_session, s)) return;
            LiveDetail = ls.Error ?? (ls.Provider is { } p
                ? Loc.F("Live.DetailFormat", p.Split(':').Last(), $"{Math.Round(ls.Fps ?? 1):F0}")
                : null);
            if (!ls.On && Live) EndLive(notify: false);
        });
        s.Events.Say = txt => _dispatcher.BeginInvoke(() => _demoSaid = txt);
        s.Events.Label = lbl => _dispatcher.BeginInvoke(() => Label = BuddyStateExtensions.FromLabel(lbl.Label));
        s.Events.Task = t => _dispatcher.BeginInvoke(() => OnTaskUpdated(t));
        s.Events.CommandDone = (c, o) => _dispatcher.BeginInvoke(() => OnCommandDone(c, o));
        s.Events.Clock = c => _dispatcher.BeginInvoke(() => OnClockReport(c));
        s.Events.ConfirmRequested = r => _dispatcher.BeginInvoke(() =>
        {
            if (r.CmdId is not null) _confirmStarted[r.CmdId] = DateTime.UtcNow;
        });
        s.Events.TalkDown = () => _dispatcher.BeginInvoke(StartListening);
        s.Events.TalkUp = () => _dispatcher.BeginInvoke(StopListening);

        Status = ConnectionStatus.Connecting;
        _session = s;
        s.Start();
    }

    public void Ask(string text)
    {
        var t = text.Trim();
        if (t.Length == 0) return;
        if (_session is not null && Status == ConnectionStatus.Connected)
        {
            _session.SendText(t);
        }
        else
        {
            _pendingText.Add(t);
            if (Status != ConnectionStatus.Connecting) Connect();
        }
        Draft = "";
    }

    public void RunDemo()
    {
        if (MissingKeyMessage is { } missing)
        {
            DemoResultText = missing + Loc.T("App.MissingKeyDemoSuffix");
            DemoState = DemoRunState.Failed;
            return;
        }
        DemoState = DemoRunState.Running;
        DemoPlanned = 0;
        DemoResultText = "";
        _demoSaid = "";
        _demoTaskId = null;
        _forcedMode = InputMode.DryRun;
        _pendingText.Clear();
        _pendingText.Add(Loc.T("Onboarding.Try.Prompt"));
        Connect();
    }

    private void DemoProgress(TaskUpdated t)
    {
        if (DemoState != DemoRunState.Running) return;
        _demoTaskId ??= t.TaskId;
        if (t.TaskId != _demoTaskId || t.State is not ("done" or "stopped")) return;
        var planned = Tasks.FirstOrDefault(x => x.Id == t.TaskId)?.Steps.Count ?? 0;
        DemoPlanned = planned;
        if (t.State == "done")
        {
            var quoted = string.IsNullOrEmpty(_demoSaid) ? "" : $"\u201C{_demoSaid}\u201D\n";
            DemoResultText = planned == 1
                ? Loc.F("Onboarding.Try.PlannedOne", quoted)
                : Loc.F("Onboarding.Try.PlannedMany", quoted, planned);
            DemoState = DemoRunState.Done;
        }
        else
        {
            DemoResultText = t.Notes?.LastOrDefault() ?? Loc.T("Onboarding.Try.StoppedEarly");
            DemoState = DemoRunState.Failed;
        }
        _forcedMode = null;
        Connect();
    }

    public void Stop()
    {
        _pendingText.Clear();
        _session?.UserStop();
    }

    public void SetLive(bool on)
    {
        if (on == Live) return;
        if (!on)
        {
            EndLive(notify: true);
            return;
        }
        if (Listening) StopListening();
        try
        {
            _mic.Start();
        }
        catch
        {
            Overlay.ShowError(Loc.T("Error.MicUnavailable"));
            return;
        }
        Live = true;
        LiveDetail = Loc.T("Live.Starting");
        if (_session is not null && Status == ConnectionStatus.Connected)
        {
            _session.StartLive(LiveProvider);
        }
        else if (Status != ConnectionStatus.Connecting)
        {
            Connect();
        }
        Overlay.SetState("Listening");
    }

    private void EndLive(bool notify)
    {
        if (!Live) return;
        Live = false;
        LiveDetail = null;
        _mic.Stop();
        if (notify) _session?.StopLive();
        Overlay.Model.SetMicLevel(0);
        Overlay.SetState("Idle");
    }

    public void StartListening()
    {
        if (Listening || Live) return;
        if (_session is null || Status != ConnectionStatus.Connected) Connect();
        _session?.ResumeInput();
        try
        {
            _mic.Start();
            Listening = true;
            Overlay.SetState("Listening");
        }
        catch
        {
            Overlay.ShowError(Loc.T("Error.MicUnavailable"));
        }
    }

    public void StopListening()
    {
        if (!Listening || Live) return;
        _mic.Stop();
        Listening = false;
        _session?.EndAudio();
        Overlay.SetState("Thinking");
    }

    private void OnTaskUpdated(TaskUpdated t)
    {
        var existing = Tasks.FirstOrDefault(x => x.Id == t.TaskId);
        if (existing is not null)
        {
            existing.State = t.State;
            existing.Title = t.Title;
            if (t.Notes is not null) existing.Notes = t.Notes;
            if (t.State is "done" or "stopped") existing.Ended ??= DateTime.Now;
        }
        else
        {
            Tasks.Insert(0, new TaskRecord
            {
                Id = t.TaskId,
                Title = t.Title,
                State = t.State,
                Started = DateTime.Now,
                Mode = EffectiveMode.ToWire(),
                Notes = t.Notes ?? [],
            });
        }
        HistoryStore.Save(Tasks);
        OnPropertyChanged(nameof(CurrentTask));
        OnPropertyChanged(nameof(RecentTasks));
        NotifyStateChanged();
        DemoProgress(t);
    }

    private void OnCommandDone(WireCommand c, ExecOutcome o)
    {
        var active = CurrentTask;
        if (active is null) return;
        var step = new StepRecord
        {
            Id = c.CmdId,
            Line = c.Line,
            Text = StepRecord.WordsFor(c.Line),
            Status = o.Ok ? StepStatus.Done : StepStatus.Failed,
            Ok = o.Ok,
            Via = o.Via,
        };
        if (_confirmStarted.Remove(c.CmdId, out var startedAt))
        {
            step.WaitedMs = (DateTime.UtcNow - startedAt).TotalMilliseconds;
        }
        var idx = active.Steps.FindIndex(s => s.Id == c.CmdId);
        if (idx >= 0) active.Steps[idx] = step;
        else active.Steps.Add(step);
        OnPropertyChanged(nameof(CurrentTask));
        NotifyStateChanged();
    }

    private void OnClockReport(ClockReport c)
    {
        foreach (var t in Tasks)
        {
            var s = t.Steps.FirstOrDefault(x => x.Id == c.CmdId);
            if (s is not null)
            {
                s.See = c.Obs;
                s.Send = c.Net;
                s.Think = c.Inf;
                s.Act = c.Disp;
                s.App = c.App;
                s.Check = c.Fb;
                HistoryStore.Save(Tasks);
                NotifyStateChanged();
                return;
            }
        }
    }

    private void SaveSettings() => SettingsStore.Save(_settings);
    private void NotifyStateChanged() => StateChanged?.Invoke();

    private void OnPropertyChanged([CallerMemberName] string? name = null) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));

    /// <summary>Creates a deterministic sample state for `--shot` visual previews.</summary>
    public static AppState CreateSample()
    {
        var s = new AppState(loadPersistence: false);
        s._status = ConnectionStatus.Connected;
        s._label = BuddyState.Waiting;
        s._settings.Mode = "background";
        s._settings.Provider = "Demo";
        s._settings.Model = "demo";
        s._settings.Countdown = 3;
        s._settings.Language = LocalizationCatalog.ToSettingString(Loc.Setting);

        var nowTask = new TaskRecord
        {
            Id = "101",
            Title = Loc.T("Sample.NowTitle"),
            State = "active",
            Started = DateTime.Now.AddSeconds(-7),
            Mode = "background",
            Steps =
            [
                new StepRecord { Id = "c1", Line = "say \"search for Jev\"", Text = Loc.T("Sample.NowStep1"), Status = StepStatus.Done, Think = 900 },
                new StepRecord { Id = "c2", Line = "click 410 180", Text = Loc.T("Sample.NowStep2"), Status = StepStatus.Done, See = 60, Send = 40, Think = 760, Act = 120, App = 90, Check = 40 },
                new StepRecord { Id = "c3", Line = "type \"Jev\"", Text = Loc.T("Sample.NowStep3"), Status = StepStatus.Done, See = 50, Send = 35, Think = 540, Act = 95, App = 55, Check = 25 },
                new StepRecord { Id = "c4", Line = "click 580 180", Text = Loc.T("Sample.NowStep4"), Status = StepStatus.Waiting },
                new StepRecord { Id = "c5", Line = "inspect 300 240 420 200", Text = Loc.T("Sample.NowStep5"), Status = StepStatus.Todo },
            ],
        };

        var doneToday = new TaskRecord
        {
            Id = "100",
            Title = Loc.T("Sample.DoneTodayTitle"),
            State = "done",
            Started = DateTime.Now.AddMinutes(-18),
            Ended = DateTime.Now.AddMinutes(-18).AddSeconds(4.2),
            Mode = "background",
            Notes = [Loc.T("Sample.DoneTodayNote")],
            Steps =
            [
                new StepRecord { Id = "d1", Line = "press win+e", Text = Loc.T("Sample.DoneTodayStep1"), Status = StepStatus.Done, See = 45, Send = 30, Think = 620, Act = 110, App = 340, Check = 80 },
                new StepRecord { Id = "d2", Line = "click 220 340", Text = Loc.T("Sample.DoneTodayStep2"), Status = StepStatus.Done, See = 40, Send = 28, Think = 580, Act = 95, App = 210, Check = 65 },
                new StepRecord { Id = "d3", Line = "click 620 140", Text = Loc.T("Sample.DoneTodayStep3"), Status = StepStatus.Done, See = 42, Send = 30, Think = 610, Act = 1200, App = 190, Check = 70, WaitedMs = 950 },
            ],
        };

        var doneYesterday = new TaskRecord
        {
            Id = "99",
            Title = Loc.T("Sample.DoneYesterdayTitle"),
            State = "done",
            Started = DateTime.Now.AddDays(-1).AddHours(-2),
            Ended = DateTime.Now.AddDays(-1).AddHours(-2).AddSeconds(8.5),
            Mode = "dry-run",
            Steps =
            [
                new StepRecord { Id = "y1", Line = "click 510 210", Text = Loc.T("Sample.DoneYesterdayStep1"), Status = StepStatus.Done, See = 50, Send = 35, Think = 840, Act = 110, App = 180, Check = 50 },
                new StepRecord { Id = "y2", Line = "type \"Tuesday 2pm or 4pm works for me.\"", Text = Loc.T("Sample.DoneYesterdayStep2"), Status = StepStatus.Done, See = 40, Send = 30, Think = 710, Act = 180, App = 120, Check = 40 },
            ],
        };

        s.Tasks.Add(nowTask);
        s.Tasks.Add(doneToday);
        s.Tasks.Add(doneYesterday);
        return s;
    }

    public void Dispose()
    {
        _session?.Close();
        _mic.Dispose();
        _brain.Stop();
        Overlay.Dispose();
    }
}
