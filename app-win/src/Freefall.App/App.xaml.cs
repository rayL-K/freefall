using System.Windows;
using System.Windows.Interop;
using Freefall.App.Services;
using Freefall.App.Theme;
using Freefall.App.ViewModels;
using Freefall.App.Views;
using Freefall.Client;
using Freefall.Core;
using Freefall.Core.Localization;
using Microsoft.Win32;

namespace Freefall.App;

public partial class App : System.Windows.Application
{
    private AppState? _state;
    private TrayIconService? _tray;
    private PopoverWindow? _popover;
    private SettingsWindow? _settings;
    private HistoryWindow? _history;
    private OnboardingWindow? _onboarding;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        Displays.EnsureDpiAwareness();

        if (e.Args.Contains("--shot"))
        {
            var code = Shots.Run(e.Args);
            Shutdown(code);
            return;
        }

        _state = new AppState();
        ThemeManager.Apply(_state.ThemeModeSetting);
        Loc.Apply(_state.LanguageSetting);
        SystemEvents.UserPreferenceChanged += OnUserPreferenceChanged;

        _state.Overlay.Show();
        _state.StateChanged += RefreshTray;

        _tray = new TrayIconService();
        _tray.OnTogglePopover += TogglePopover;
        _tray.OnOpenSettings += () => ShowWindow("settings");
        _tray.OnOpenHistory += () => ShowWindow("history");
        _tray.OnToggleLive += () => _state.SetLive(!_state.Live);
        _tray.OnSelectMode += m => _state.Mode = InputModeExtensions.ParseWire(m, InputMode.Background);
        _tray.OnQuit += QuitApp;
        RefreshTray();

        if (!_state.Onboarded)
        {
            ShowWindow("onboarding");
        }
        else
        {
            _state.Connect();
        }
    }

    private void OnUserPreferenceChanged(object sender, UserPreferenceChangedEventArgs e)
    {
        if (e.Category != UserPreferenceCategory.General || _state is null) return;
        if (_state.ThemeModeSetting == AppThemeMode.System)
        {
            Dispatcher.BeginInvoke(() =>
            {
                ThemeManager.Apply(AppThemeMode.System);
                RefreshTray();
            });
        }
        if (_state.LanguageSetting == AppLanguage.System)
        {
            Dispatcher.BeginInvoke(() =>
            {
                Loc.Apply(AppLanguage.System);
                RefreshTray();
            });
        }
    }

    private void RefreshTray()
    {
        if (_state is null || _tray is null) return;
        _tray.RefreshState(
            _state.Label != Overlay.BuddyState.Idle,
            _state.StatusLabel,
            _state.Live,
            _state.Mode.ToWire(),
            _state.DriveConsent);
    }

    private void TogglePopover()
    {
        if (_state is null) return;
        if (_popover is null)
        {
            _popover = new PopoverWindow(
                _state,
                () => ShowWindow("settings"),
                () => ShowWindow("history"),
                QuitApp);
        }

        if (_popover.IsVisible)
        {
            _popover.Hide();
            return;
        }

        _popover.RefreshAll();
        PositionPopoverNearTray(_popover);
        _popover.SuppressDeactivateBriefly();
        _popover.Show();
        _popover.Activate();
    }

    private static void PositionPopoverNearTray(PopoverWindow pop)
    {
        var ptr = Displays.Pointer();
        var work = Displays.WorkAreaForPoint(ptr.X, ptr.Y);
        var display = Displays.ForPoint(ptr.X, ptr.Y) ?? Displays.Primary();
        var scale = display?.Scale ?? 1.0;

        // Measure desired height in DIPs
        var root = (FrameworkElement)pop.Content;
        root.Measure(new System.Windows.Size(pop.Width, 1200));
        var hDip = root.DesiredSize.Height > 0 ? root.DesiredSize.Height : 360;

        var workRightDip = work.MaxX / scale;
        var workBottomDip = work.MaxY / scale;
        var workLeftDip = work.X / scale;
        var workTopDip = work.Y / scale;

        var left = Math.Max(workLeftDip + 8, workRightDip - pop.Width - 6);
        var top = Math.Max(workTopDip + 8, workBottomDip - hDip - 6);
        pop.Left = left;
        pop.Top = top;
    }

    private void ShowWindow(string name)
    {
        if (_state is null) return;
        _popover?.Hide();

        switch (name)
        {
            case "onboarding":
                if (_onboarding is null || !_onboarding.IsLoaded)
                {
                    _onboarding = new OnboardingWindow(_state, () => _state.Connect());
                    _onboarding.Closed += (_, _) => _onboarding = null;
                }
                _onboarding.Show();
                _onboarding.Activate();
                break;

            case "settings":
                if (_settings is null || !_settings.IsLoaded)
                {
                    _settings = new SettingsWindow(_state);
                    _settings.Closed += (_, _) => _settings = null;
                }
                _settings.Show();
                _settings.Activate();
                break;

            case "history":
                if (_history is null || !_history.IsLoaded)
                {
                    _history = new HistoryWindow(_state);
                    _history.Closed += (_, _) => _history = null;
                }
                _history.Show();
                _history.Activate();
                break;
        }
    }

    private void QuitApp()
    {
        SystemEvents.UserPreferenceChanged -= OnUserPreferenceChanged;
        _tray?.Dispose();
        _state?.Dispose();
        Shutdown(0);
    }

    protected override void OnExit(ExitEventArgs e)
    {
        SystemEvents.UserPreferenceChanged -= OnUserPreferenceChanged;
        _tray?.Dispose();
        _state?.Dispose();
        base.OnExit(e);
    }
}
