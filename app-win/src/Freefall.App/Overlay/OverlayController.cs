using System.Windows.Threading;
using Freefall.App.Services;
using Freefall.Client;
using Freefall.Core;
using Microsoft.Win32;
using WpfApp = System.Windows.Application;

namespace Freefall.App.Overlay;

/// <summary>
/// Manages per-display OverlayWindows and steps BuddyModel at ~60 Hz on the WPF UI dispatcher.
/// Implements IOverlaySink for ClientSession.
/// </summary>
public sealed class OverlayController : IOverlaySink, IDisposable
{
    public BuddyModel Model { get; } = new();

    private readonly Dispatcher _dispatcher;
    private readonly List<OverlayWindow> _windows = [];
    private DispatcherTimer? _timer;
    private bool _visibleToCapture;
    private bool _started;

    public bool VisibleToCapture => _visibleToCapture;

    public Action? OnStopRequested
    {
        get => Model.OnStop;
        set => Model.OnStop = value;
    }

    public Action<string, bool>? OnConfirmDecision
    {
        get => Model.OnConfirm;
        set => Model.OnConfirm = value;
    }

    public OverlayController(Dispatcher? dispatcher = null)
    {
        _dispatcher = dispatcher ?? WpfApp.Current.Dispatcher;
        Loc.LanguageChanged += OnLanguageChanged;
    }

    private void OnLanguageChanged() => _dispatcher.BeginInvoke(Model.RefreshLocalization);

    public void Show()
    {
        if (_started) return;
        _started = true;
        Rebuild();
        _timer = new DispatcherTimer(DispatcherPriority.Render, _dispatcher)
        {
            Interval = TimeSpan.FromMilliseconds(16),
        };
        _timer.Tick += (_, _) => Step();
        _timer.Start();
        SystemEvents.DisplaySettingsChanged += OnDisplayChanged;
    }

    public void Hide()
    {
        _started = false;
        _timer?.Stop();
        _timer = null;
        SystemEvents.DisplaySettingsChanged -= OnDisplayChanged;
        foreach (var w in _windows)
        {
            try { w.Close(); } catch { }
        }
        _windows.Clear();
        OwnWindows.SetTakingClicks([]);
    }

    private void OnDisplayChanged(object? sender, EventArgs e)
    {
        _dispatcher.BeginInvoke(Rebuild);
    }

    public void Rebuild()
    {
        Model.RefreshDockPoint();
        foreach (var w in _windows)
        {
            try { w.Close(); } catch { }
        }
        _windows.Clear();
        foreach (var d in Displays.All())
        {
            var win = new OverlayWindow(d, Model);
            win.Show();
            win.SetVisibleToCapture(_visibleToCapture);
            _windows.Add(win);
        }
    }

    public void SetVisibleToCapture(bool visible)
    {
        _visibleToCapture = visible;
        _dispatcher.BeginInvoke(() =>
        {
            foreach (var w in _windows)
            {
                w.SetVisibleToCapture(visible);
            }
        });
    }

    private void Step()
    {
        var ptr = Displays.Pointer();
        Model.Advance(ptr);

        RectD? activePill = null;
        foreach (var w in _windows)
        {
            var pill = w.RefreshAndGetGlobalPillRect();
            if (pill is RectD r)
            {
                activePill = r;
            }
        }
        Model.PillRect = activePill;

        if (activePill is RectD pr)
        {
            var hitRect = new RectD(pr.X - 2, pr.Y - 2, pr.Width + 4, pr.Height + 4);
            OwnWindows.SetTakingClicks([hitRect]);
            var overPill = hitRect.Contains(ptr.X, ptr.Y);
            foreach (var w in _windows)
            {
                w.SetClickThrough(!overPill);
            }
        }
        else
        {
            OwnWindows.SetTakingClicks([]);
            foreach (var w in _windows)
            {
                w.SetClickThrough(true);
            }
        }
    }

    // IOverlaySink thread-safe marshalling
    public void SetLabel(string label, string? detail = null) =>
        _dispatcher.BeginInvoke(() => Model.SetLabel(label, detail));

    public void SetState(string state, string? text = null) =>
        _dispatcher.BeginInvoke(() => Model.SetState(BuddyStateExtensions.FromLabel(state), text));

    public void ShowError(string message) =>
        _dispatcher.BeginInvoke(() => Model.ShowError(message));

    public void Say(string text) =>
        _dispatcher.BeginInvoke(() => Model.Say(text));

    public void Transcript(string text) =>
        _dispatcher.BeginInvoke(() => Model.Transcript(text));

    public void RequestConfirm(string id, string summary, double countdownSeconds) =>
        _dispatcher.BeginInvoke(() => Model.RequestConfirm(id, summary, countdownSeconds));

    public void AnswerConfirm(bool approved) =>
        _dispatcher.BeginInvoke(() => Model.AnswerConfirm(approved));

    public void DrawInk(string shape, double x, double y, double w, double h, int ttlMs, string? text = null) =>
        _dispatcher.BeginInvoke(() => Model.AddInk(new BuddyInk(
            Guid.NewGuid(),
            shape,
            new RectD(x, y, w, h),
            BuddyModel.Now + ttlMs / 1000.0,
            text)));

    public void FlyTo(PointD globalTarget, Action onLanded) =>
        _dispatcher.BeginInvoke(() => Model.Fly(globalTarget, onLanded));

    public void Dispose()
    {
        Loc.LanguageChanged -= OnLanguageChanged;
        Hide();
    }
}
