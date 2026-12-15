using System.ComponentModel;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Shapes;
using System.Windows.Threading;
using Freefall.App.Overlay;
using Freefall.App.Services;
using Freefall.App.Theme;
using Freefall.App.ViewModels;
using Freefall.Core;
using Freefall.Core.Localization;
using InputMode = Freefall.Core.InputMode;
using WpfBrush = System.Windows.Media.Brush;
using WpfColor = System.Windows.Media.Color;
using WpfPoint = System.Windows.Point;
using WpfShapes = System.Windows.Shapes;

namespace Freefall.App.Views;

public partial class PopoverWindow : Window
{
    private readonly AppState _state;
    private readonly Action _openSettings;
    private readonly Action _openHistory;
    private readonly Action _quit;
    private readonly DispatcherTimer _tickTimer;
    private bool _suppressDeactivateClose;

    public bool AllowDeactivateHide { get; set; } = true;

    public PopoverWindow(AppState state, Action openSettings, Action openHistory, Action quit)
    {
        _state = state;
        _openSettings = openSettings;
        _openHistory = openHistory;
        _quit = quit;
        InitializeComponent();

        _state.PropertyChanged += OnStatePropertyChanged;
        _state.StateChanged += RefreshAll;
        Loc.LanguageChanged += RefreshAll;

        _tickTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(250) };
        _tickTimer.Tick += (_, _) =>
        {
            if (Visibility == Visibility.Visible && _state.CurrentTask is not null)
            {
                RefreshNowSection();
            }
        };
        _tickTimer.Start();
        Closed += (_, _) =>
        {
            _tickTimer.Stop();
            _state.PropertyChanged -= OnStatePropertyChanged;
            _state.StateChanged -= RefreshAll;
            Loc.LanguageChanged -= RefreshAll;
        };
        RefreshAll();
    }

    private void OnStatePropertyChanged(object? sender, PropertyChangedEventArgs e) => RefreshAll();

    public void SuppressDeactivateBriefly()
    {
        _suppressDeactivateClose = true;
        _ = Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, () => _suppressDeactivateClose = false);
    }

    public void RefreshAll()
    {
        // Header status
        StatusLabelText.Text = _state.StatusLabel;
        StatusDot.Fill = _state.Status switch
        {
            ConnectionStatus.Off => ThemeManager.ResourceBrush("BrushInk3", WpfColor.FromRgb(0x8C, 0x91, 0x9C)),
            ConnectionStatus.Connecting => ThemeManager.ResourceBrush("BrushHold", WpfColor.FromRgb(0xF2, 0xA6, 0x00)),
            ConnectionStatus.Unreachable => ThemeManager.ResourceBrush("BrushCutaway", WpfColor.FromRgb(0xE3, 0x36, 0x5A)),
            _ => _state.Label switch
            {
                BuddyState.Waiting or BuddyState.Paused => ThemeManager.ResourceBrush("BrushHold", WpfColor.FromRgb(0xF2, 0xA6, 0x00)),
                BuddyState.Error => ThemeManager.ResourceBrush("BrushCutaway", WpfColor.FromRgb(0xE3, 0x36, 0x5A)),
                BuddyState.Done or BuddyState.Idle => ThemeManager.ResourceBrush("BrushLanded", WpfColor.FromRgb(0x1F, 0xA9, 0x71)),
                _ => ThemeManager.ResourceBrush("BrushCanopy", WpfColor.FromRgb(0xFF, 0x62, 0x33)),
            },
        };

        // Brain banner
        if (!string.IsNullOrEmpty(_state.BrainNote) && _state.Status != ConnectionStatus.Connected)
        {
            BrainBanner.Visibility = Visibility.Visible;
            BrainNoteText.Text = _state.BrainNote;
            RetryButton.Visibility = _state.Status == ConnectionStatus.Unreachable ? Visibility.Visible : Visibility.Collapsed;
        }
        else
        {
            BrainBanner.Visibility = Visibility.Collapsed;
        }

        // Ask box
        if (AskTextBox.Text != _state.Draft)
        {
            AskTextBox.Text = _state.Draft;
        }
        AskPlaceholder.Visibility = string.IsNullOrEmpty(AskTextBox.Text) ? Visibility.Visible : Visibility.Collapsed;
        HotkeyCapText.Text = _state.TalkHotkeyLabel;
        var canopy = ThemeManager.ResourceBrush("BrushCanopy", WpfColor.FromRgb(0xFF, 0x62, 0x33));
        MicCircle.Fill = _state.Listening ? canopy : System.Windows.Media.Brushes.Transparent;
        MicGlyph.Fill = _state.Listening ? System.Windows.Media.Brushes.White : canopy;

        // Live toggle
        LiveToggle.IsChecked = _state.Live;
        LiveDot.Fill = _state.Live
            ? ThemeManager.ResourceBrush("BrushCanopy", WpfColor.FromRgb(0xFF, 0x62, 0x33))
            : ThemeManager.ResourceBrush("BrushInk3", WpfColor.FromRgb(0x8C, 0x91, 0x9C));
        LiveSubText.Text = _state.Live
            ? (_state.LiveDetail ?? Loc.T("Live.ListeningWatching"))
            : Loc.T("Popover.LiveSub");

        // Segments
        StyleSegment(SegDryRun, Loc.T("Mode.DryRun"), _state.Mode == InputMode.DryRun, false,
            LocalizationCatalog.ModeNote(Loc.Current, InputMode.DryRun));
        StyleSegment(SegBackground, Loc.T("Mode.Background"), _state.Mode == InputMode.Background, false,
            LocalizationCatalog.ModeNote(Loc.Current, InputMode.Background));
        StyleSegment(SegDrive, Loc.T("Mode.Drive"), _state.Mode == InputMode.Drive, !_state.DriveConsent,
            _state.DriveConsent ? LocalizationCatalog.ModeNote(Loc.Current, InputMode.Drive) : Loc.T("Mode.DriveDisabledTip"));
        ModeNoteText.Text = _state.ModeNote;

        RefreshNowSection();
        RefreshRecentSection();
    }

    private void StyleSegment(System.Windows.Controls.Button btn, string label, bool selected, bool disabled, string tooltip)
    {
        btn.ToolTip = tooltip;
        var fg = disabled
            ? ThemeManager.ResourceBrush("BrushInk3", WpfColor.FromRgb(0x8C, 0x91, 0x9C))
            : ThemeManager.ResourceBrush("BrushInk", WpfColor.FromRgb(0x15, 0x17, 0x1C));
        var bg = selected
            ? ThemeManager.ResourceBrush("BrushSurface", System.Windows.Media.Colors.White)
            : System.Windows.Media.Brushes.Transparent;

        var border = new Border
        {
            Height = 24,
            CornerRadius = new CornerRadius(7),
            Background = bg,
            Child = new TextBlock
            {
                Text = label,
                FontFamily = new System.Windows.Media.FontFamily(Loc.UiFontFamilyName),
                FontSize = 12,
                FontWeight = selected ? FontWeights.SemiBold : FontWeights.Normal,
                Foreground = fg,
                HorizontalAlignment = System.Windows.HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
            },
        };
        if (selected)
        {
            border.Effect = new DropShadowEffect { Color = System.Windows.Media.Colors.Black, Opacity = 0.08, BlurRadius = 3, ShadowDepth = 1, Direction = 270 };
        }
        var tpl = new ControlTemplate(typeof(System.Windows.Controls.Button));
        var fef = new FrameworkElementFactory(typeof(ContentPresenter));
        tpl.VisualTree = fef;
        btn.Template = tpl;
        btn.Content = border;
    }

    private void RefreshNowSection()
    {
        var cur = _state.CurrentTask;
        if (cur is null)
        {
            NowSection.Visibility = Visibility.Collapsed;
            return;
        }
        NowSection.Visibility = Visibility.Visible;
        NowTitleText.Text = cur.Title;
        var sec = Math.Max(0, (int)cur.DurationSeconds);
        NowElapsedText.Text = string.Create(CultureInfo.InvariantCulture, $"{sec / 60}:{sec % 60:D2}");

        NowStepsPanel.Children.Clear();
        StepLineBar.Visibility = cur.Steps.Count > 1 ? Visibility.Visible : Visibility.Collapsed;

        foreach (var s in cur.Steps)
        {
            var row = new Grid { Height = 24 };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var glyphWrap = new Border
            {
                Width = 16,
                Height = 16,
                CornerRadius = new CornerRadius(8),
                Background = ThemeManager.ResourceBrush("BrushSurfaceSunken", WpfColor.FromRgb(0xF2, 0xF3, 0xF5)),
                Margin = new Thickness(0, 0, 8, 0),
                VerticalAlignment = VerticalAlignment.Center,
                Child = BuildStepGlyph(s.Status),
            };
            Grid.SetColumn(glyphWrap, 0);
            row.Children.Add(glyphWrap);

            var txt = new TextBlock
            {
                Text = s.Text,
                FontFamily = new System.Windows.Media.FontFamily(Loc.UiFontFamilyName),
                FontSize = 12.5,
                FontWeight = s.Status is StepStatus.Active or StepStatus.Waiting ? FontWeights.SemiBold : FontWeights.Normal,
                Foreground = s.Status == StepStatus.Todo
                    ? ThemeManager.ResourceBrush("BrushInk3", WpfColor.FromRgb(0x8C, 0x91, 0x9C))
                    : ThemeManager.ResourceBrush("BrushInk", WpfColor.FromRgb(0x15, 0x17, 0x1C)),
                TextTrimming = TextTrimming.CharacterEllipsis,
                VerticalAlignment = VerticalAlignment.Center,
            };
            Grid.SetColumn(txt, 1);
            row.Children.Add(txt);

            if (s.Status == StepStatus.Waiting)
            {
                var wt = new TextBlock
                {
                    Text = Loc.F("Overlay.InSeconds", _state.Countdown),
                    FontFamily = new System.Windows.Media.FontFamily(Loc.UiFontFamilyName),
                    FontSize = 11,
                    Foreground = ThemeManager.ResourceBrush("BrushHold", WpfColor.FromRgb(0xF2, 0xA6, 0x00)),
                    VerticalAlignment = VerticalAlignment.Center,
                    Margin = new Thickness(8, 0, 0, 0),
                };
                Grid.SetColumn(wt, 2);
                row.Children.Add(wt);
            }
            else if (s.TotalMs > 0)
            {
                var dt = new TextBlock
                {
                    Text = Loc.F("Unit.Sec", string.Create(CultureInfo.InvariantCulture, $"{s.TotalMs / 1000.0:F1}")),
                    FontFamily = new System.Windows.Media.FontFamily(Loc.UiFontFamilyName),
                    FontSize = 11,
                    Foreground = ThemeManager.ResourceBrush("BrushInk3", WpfColor.FromRgb(0x8C, 0x91, 0x9C)),
                    VerticalAlignment = VerticalAlignment.Center,
                    Margin = new Thickness(8, 0, 0, 0),
                };
                Grid.SetColumn(dt, 2);
                row.Children.Add(dt);
            }

            NowStepsPanel.Children.Add(row);
        }
    }

    private void RefreshRecentSection()
    {
        var recents = _state.RecentTasks;
        RecentListPanel.Children.Clear();
        RecentEmptyText.Visibility = recents.Count == 0 ? Visibility.Visible : Visibility.Collapsed;

        foreach (var t in recents)
        {
            var row = new Grid { Height = 26 };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var glyph = BuildStepGlyph(t.Landed ? StepStatus.Done : StepStatus.Failed);
            glyph.Margin = new Thickness(0, 0, 8, 0);
            Grid.SetColumn(glyph, 0);
            row.Children.Add(glyph);

            var title = new TextBlock
            {
                Text = t.Title,
                FontFamily = new System.Windows.Media.FontFamily(Loc.UiFontFamilyName),
                FontSize = 12.5,
                Foreground = ThemeManager.ResourceBrush("BrushInk", WpfColor.FromRgb(0x15, 0x17, 0x1C)),
                TextTrimming = TextTrimming.CharacterEllipsis,
                VerticalAlignment = VerticalAlignment.Center,
            };
            Grid.SetColumn(title, 1);
            row.Children.Add(title);

            var dur = new TextBlock
            {
                Text = FormatDuration(t.DurationSeconds),
                FontFamily = new System.Windows.Media.FontFamily(Loc.UiFontFamilyName),
                FontSize = 11,
                Foreground = ThemeManager.ResourceBrush("BrushInk3", WpfColor.FromRgb(0x8C, 0x91, 0x9C)),
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(8, 0, 0, 0),
            };
            Grid.SetColumn(dur, 2);
            row.Children.Add(dur);

            var ago = new TextBlock
            {
                Text = FormatAgo(t.Started),
                FontFamily = new System.Windows.Media.FontFamily(Loc.UiFontFamilyName),
                FontSize = 11,
                Foreground = ThemeManager.ResourceBrush("BrushInk3", WpfColor.FromRgb(0x8C, 0x91, 0x9C)),
                HorizontalAlignment = System.Windows.HorizontalAlignment.Right,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(8, 0, 0, 0),
            };
            Grid.SetColumn(ago, 3);
            row.Children.Add(ago);

            RecentListPanel.Children.Add(row);
        }
    }

    public static FrameworkElement BuildStepGlyph(StepStatus status)
    {
        var grid = new Grid { Width = 16, Height = 16 };
        switch (status)
        {
            case StepStatus.Done:
                grid.Children.Add(new Ellipse { Fill = ThemeManager.ResourceBrush("BrushCanopySoft", WpfColor.FromArgb(32, 0xFF, 0x62, 0x33)) });
                grid.Children.Add(new WpfShapes.Path
                {
                    Data = Geometry.Parse("M4.5,8.2 L7.0,10.7 L11.5,5.6"),
                    Stroke = ThemeManager.ResourceBrush("BrushCanopy", WpfColor.FromRgb(0xFF, 0x62, 0x33)),
                    StrokeThickness = 1.6,
                    StrokeStartLineCap = PenLineCap.Round,
                    StrokeEndLineCap = PenLineCap.Round,
                    StrokeLineJoin = PenLineJoin.Round,
                });
                break;
            case StepStatus.Active:
                grid.Children.Add(new Ellipse { Fill = ThemeManager.ResourceBrush("BrushCanopySoft", WpfColor.FromArgb(32, 0xFF, 0x62, 0x33)) });
                grid.Children.Add(new Ellipse
                {
                    Width = 6,
                    Height = 6,
                    Fill = ThemeManager.ResourceBrush("BrushCanopy", WpfColor.FromRgb(0xFF, 0x62, 0x33)),
                });
                break;
            case StepStatus.Waiting:
                grid.Children.Add(new Ellipse
                {
                    Margin = new Thickness(2),
                    Stroke = ThemeManager.ResourceBrush("BrushHold", WpfColor.FromRgb(0xF2, 0xA6, 0x00)),
                    StrokeThickness = 2,
                });
                break;
            case StepStatus.Todo:
                grid.Children.Add(new Ellipse
                {
                    Margin = new Thickness(1.5),
                    Stroke = ThemeManager.ResourceBrush("BrushInk3", WpfColor.FromRgb(0x8C, 0x91, 0x9C)),
                    StrokeThickness = 1.1,
                });
                break;
            case StepStatus.Failed:
                grid.Children.Add(new Ellipse { Fill = ThemeManager.ResourceBrush("BrushCutawaySoft", WpfColor.FromArgb(36, 0xE3, 0x36, 0x5A)) });
                grid.Children.Add(new WpfShapes.Path
                {
                    Data = Geometry.Parse("M5.2,5.2 L10.8,10.8 M10.8,5.2 L5.2,10.8"),
                    Stroke = ThemeManager.ResourceBrush("BrushCutaway", WpfColor.FromRgb(0xE3, 0x36, 0x5A)),
                    StrokeThickness = 1.5,
                    StrokeStartLineCap = PenLineCap.Round,
                    StrokeEndLineCap = PenLineCap.Round,
                });
                break;
        }
        return grid;
    }

    public static string FormatDuration(double s)
    {
        if (s < 10) return Loc.F("Unit.Sec", string.Create(CultureInfo.InvariantCulture, $"{s:F1}"));
        if (s < 60) return Loc.F("Unit.Sec", string.Create(CultureInfo.InvariantCulture, $"{s:F0}"));
        if (s < 3600) return Loc.F("Unit.Min", string.Create(CultureInfo.InvariantCulture, $"{s / 60:F0}"));
        return Loc.F("Unit.Hour", string.Create(CultureInfo.InvariantCulture, $"{s / 3600:F0}"));
    }

    private static string FormatAgo(DateTime dt)
    {
        var s = (DateTime.Now - dt).TotalSeconds;
        if (s < 3600) return Loc.F("Unit.AgoMin", Math.Max(1, (int)(s / 60)));
        if (s < 86400) return Loc.F("Unit.AgoHour", (int)(s / 3600));
        return dt.ToString("ddd", Loc.Culture);
    }

    private void OnWindowDeactivated(object? sender, EventArgs e)
    {
        if (AllowDeactivateHide && !_suppressDeactivateClose)
        {
            Hide();
        }
    }

    private void OnAskGotFocus(object sender, RoutedEventArgs e)
    {
        AskBoxBorder.BorderBrush = ThemeManager.ResourceBrush("BrushCanopy", WpfColor.FromRgb(0xFF, 0x62, 0x33));
        AskBoxBorder.BorderThickness = new Thickness(1.5);
    }

    private void OnAskLostFocus(object sender, RoutedEventArgs e)
    {
        AskBoxBorder.BorderBrush = ThemeManager.ResourceBrush("BrushHairline", WpfColor.FromArgb(26, 21, 23, 28));
        AskBoxBorder.BorderThickness = new Thickness(1);
    }

    private void OnAskTextChanged(object sender, TextChangedEventArgs e)
    {
        _state.Draft = AskTextBox.Text;
        AskPlaceholder.Visibility = string.IsNullOrEmpty(AskTextBox.Text) ? Visibility.Visible : Visibility.Collapsed;
    }

    private void OnAskKeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            _state.Ask(AskTextBox.Text);
            e.Handled = true;
        }
    }

    private void OnMicClick(object sender, RoutedEventArgs e)
    {
        if (_state.Listening) _state.StopListening();
        else _state.StartListening();
    }

    private void OnLiveToggleClick(object sender, RoutedEventArgs e) => _state.SetLive(LiveToggle.IsChecked == true);
    private void OnSelectDryRun(object sender, RoutedEventArgs e) => _state.Mode = InputMode.DryRun;
    private void OnSelectBackground(object sender, RoutedEventArgs e) => _state.Mode = InputMode.Background;
    private void OnSelectDrive(object sender, RoutedEventArgs e) { if (_state.DriveConsent) _state.Mode = InputMode.Drive; }
    private void OnStopTaskClick(object sender, RoutedEventArgs e) => _state.Stop();
    private void OnRetryClick(object sender, RoutedEventArgs e) => _state.Connect();
    private void OnSettingsClick(object sender, RoutedEventArgs e) { Hide(); _openSettings(); }
    private void OnHistoryClick(object sender, RoutedEventArgs e) { Hide(); _openHistory(); }
    private void OnQuitClick(object sender, RoutedEventArgs e) => _quit();
}
