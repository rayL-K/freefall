using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Shapes;
using Freefall.App.Controls;
using Freefall.App.Services;
using Freefall.App.Theme;
using Freefall.App.ViewModels;
using Freefall.Client;
using Freefall.Core;
using InputMode = Freefall.Core.InputMode;
using WpfColor = System.Windows.Media.Color;
using WpfShapes = System.Windows.Shapes;

namespace Freefall.App.Views;

public partial class SettingsWindow : Window
{
    public enum SettingsPane
    {
        General,
        Voice,
        Models,
        Safety,
        Shortcuts,
        Privacy,
        About,
    }

    private readonly AppState _state;
    private SettingsPane _activePane = SettingsPane.General;
    private string _selectedKeyAccount = "OPENAI_API_KEY";
    private bool _replacingKey;

    public SettingsWindow(AppState state, SettingsPane initialPane = SettingsPane.General)
    {
        _state = state;
        _activePane = initialPane;
        InitializeComponent();
        _state.PropertyChanged += OnStateChanged;
        _state.StateChanged += Render;
        Render();
    }

    private void OnStateChanged(object? sender, PropertyChangedEventArgs e) => Render();

    public void SelectPane(SettingsPane pane)
    {
        _activePane = pane;
        Render();
    }

    private void Render()
    {
        RenderSidebar();
        PaneTitleText.Text = _activePane.ToString();
        DetailStack.Children.Clear();

        switch (_activePane)
        {
            case SettingsPane.General:
                RenderGeneral();
                break;
            case SettingsPane.Voice:
                RenderVoice();
                break;
            case SettingsPane.Models:
                RenderModels();
                break;
            case SettingsPane.Safety:
                RenderSafety();
                break;
            case SettingsPane.Shortcuts:
                RenderShortcuts();
                break;
            case SettingsPane.Privacy:
                RenderPrivacy();
                break;
            case SettingsPane.About:
                RenderAbout();
                break;
        }
    }

    private void RenderSidebar()
    {
        SidebarPanel.Children.Clear();
        var items = new (SettingsPane Pane, string Title, WpfColor BadgeColor, string IconData)[]
        {
            (SettingsPane.General, "General", WpfColor.FromRgb(0x73, 0x7A, 0x87), "M12,15.5A3.5,3.5 0 0,1 8.5,12A3.5,3.5 0 0,1 12,8.5A3.5,3.5 0 0,1 15.5,12A3.5,3.5 0 0,1 12,15.5M19.43,12.97C19.47,12.65 19.5,12.33 19.5,12C19.5,11.67 19.47,11.34 19.43,11L21.54,9.37C21.73,9.22 21.78,8.95 21.66,8.73L19.66,5.27C19.54,5.05 19.27,4.96 19.05,5.05L16.56,6.05C16.04,5.66 15.5,5.32 14.87,5.07L14.5,2.42C14.46,2.18 14.25,2 14,2H10C9.75,2 9.54,2.18 9.5,2.42L9.13,5.07C8.5,5.32 7.96,5.66 7.44,6.05L4.95,5.05C4.73,4.96 4.46,5.05 4.34,5.27L2.34,8.73C2.21,8.95 2.27,9.22 2.46,9.37L4.57,11C4.53,11.34 4.5,11.67 4.5,12C4.5,12.33 4.53,12.65 4.57,12.97L2.46,14.63C2.27,14.78 2.21,15.05 2.34,15.27L4.34,18.73C4.46,18.95 4.73,19.03 4.95,18.95L7.44,17.94C7.96,18.34 8.5,18.68 9.13,18.93L9.5,21.58C9.54,21.82 9.75,22 10,22H14C14.25,22 14.46,21.82 14.5,21.58L14.87,18.93C15.5,18.67 16.04,18.34 16.56,17.94L19.05,18.95C19.27,19.03 19.54,18.95 19.66,18.73L21.66,15.27C21.78,15.05 21.73,14.78 21.54,14.63L19.43,12.97Z"),
            (SettingsPane.Voice, "Voice", WpfColor.FromRgb(0xFF, 0x62, 0x33), "M12,14A3,3 0 0,0 15,11V5A3,3 0 0,0 12,2A3,3 0 0,0 9,5V11A3,3 0 0,0 12,14M19,11C19,14.53 16.39,17.44 13,17.93V21H11V17.93C7.61,17.44 5,14.53 5,11H7A5,5 0 0,0 12,16A5,5 0 0,0 17,11H19Z"),
            (SettingsPane.Models, "Models", WpfColor.FromRgb(0x5E, 0x9B, 0xFF), "M6,6H18V18H6V6M9,9V15H15V9H9Z"),
            (SettingsPane.Safety, "Safety", WpfColor.FromRgb(0xF2, 0xA6, 0x00), "M12,2L4,5V11C4,16.55 7.41,21.74 12,23C16.59,21.74 20,16.55 20,11V5L12,2Z"),
            (SettingsPane.Shortcuts, "Shortcuts", WpfColor.FromRgb(0x73, 0x7A, 0x87), "M7,5A2,2 0 0,0 5,7V9H9V7A2,2 0 0,0 7,5M17,5A2,2 0 0,0 15,7V9H19V7A2,2 0 0,0 17,5M9,9H15V15H9V9M5,15V17A2,2 0 0,0 7,19A2,2 0 0,0 9,17V15H5M15,15V17A2,2 0 0,0 17,19A2,2 0 0,0 19,17V15H15Z"),
            (SettingsPane.Privacy, "Privacy", WpfColor.FromRgb(0x1F, 0xA9, 0x71), "M12,17A2,2 0 0,0 14,15C14,13.89 13.1,13 12,13A2,2 0 0,0 10,15A2,2 0 0,0 12,17M18,8H17V6A5,5 0 0,0 7,6V8H6A2,2 0 0,0 4,10V20A2,2 0 0,0 6,22H18A2,2 0 0,0 20,20V10A2,2 0 0,0 18,8M8.9,8V6A3.1,3.1 0 0,1 15.1,6V8H8.9Z"),
            (SettingsPane.About, "About", WpfColor.FromRgb(0x73, 0x7A, 0x87), "M11,9H13V7H11M12,20C7.59,20 4,16.41 4,12C4,7.59 7.59,4 12,4C16.41,4 20,7.59 20,12C20,16.41 16.41,20 12,20M11,17H13V11H11V17Z"),
        };

        foreach (var item in items)
        {
            var selected = item.Pane == _activePane;
            var btn = new System.Windows.Controls.Button
            {
                Cursor = System.Windows.Input.Cursors.Hand,
                Margin = new Thickness(0, 0, 0, 2),
            };
            var row = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            row.Children.Add(new Border
            {
                Width = 20,
                Height = 20,
                CornerRadius = new CornerRadius(5),
                Background = new SolidColorBrush(WpfColor.FromArgb(220, item.BadgeColor.R, item.BadgeColor.G, item.BadgeColor.B)),
                Margin = new Thickness(0, 0, 9, 0),
                Child = new WpfShapes.Path
                {
                    Data = Geometry.Parse(item.IconData),
                    Fill = System.Windows.Media.Brushes.White,
                    Stretch = Stretch.Uniform,
                    Width = 11,
                    Height = 11,
                },
            });
            row.Children.Add(new TextBlock
            {
                Text = item.Title,
                FontSize = 13,
                FontWeight = selected ? FontWeights.SemiBold : FontWeights.Normal,
                Foreground = selected
                    ? ThemeManager.ResourceBrush("BrushCanopy", WpfColor.FromRgb(0xFF, 0x62, 0x33))
                    : ThemeManager.ResourceBrush("BrushInk", WpfColor.FromRgb(0x15, 0x17, 0x1C)),
                VerticalAlignment = VerticalAlignment.Center,
            });

            var container = new Border
            {
                Height = 32,
                Padding = new Thickness(8, 0, 8, 0),
                CornerRadius = new CornerRadius(7),
                Background = selected
                    ? ThemeManager.ResourceBrush("BrushCanopySoft", WpfColor.FromArgb(30, 0xFF, 0x62, 0x33))
                    : System.Windows.Media.Brushes.Transparent,
                Child = row,
            };

            var tpl = new ControlTemplate(typeof(System.Windows.Controls.Button));
            tpl.VisualTree = new FrameworkElementFactory(typeof(ContentPresenter));
            btn.Template = tpl;
            btn.Content = container;
            btn.Click += (_, _) => SelectPane(item.Pane);
            SidebarPanel.Children.Add(btn);
        }
    }

    private void RenderGeneral()
    {
        AddGroupHeader("Behaviour");
        var rows = new List<UIElement>();

        // Input mode segments
        var segTrack = new Border { CornerRadius = new CornerRadius(8), Padding = new Thickness(2), Background = ThemeManager.ResourceBrush("BrushSurface", System.Windows.Media.Colors.White), Width = 250 };
        var segGrid = new Grid();
        for (var i = 0; i < 3; i++) segGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

        void AddSeg(int col, InputMode m, bool disabled)
        {
            var selected = _state.Mode == m;
            var b = new Border
            {
                Height = 24,
                CornerRadius = new CornerRadius(6),
                Background = selected ? ThemeManager.ResourceBrush("BrushCanopySoft", WpfColor.FromArgb(30, 0xFF, 0x62, 0x33)) : System.Windows.Media.Brushes.Transparent,
                Child = new TextBlock
                {
                    Text = m.Title(),
                    FontSize = 11.5,
                    FontWeight = selected ? FontWeights.SemiBold : FontWeights.Normal,
                    Foreground = disabled
                        ? ThemeManager.ResourceBrush("BrushInk3", WpfColor.FromRgb(0x8C, 0x91, 0x9C))
                        : selected
                            ? ThemeManager.ResourceBrush("BrushCanopy", WpfColor.FromRgb(0xFF, 0x62, 0x33))
                            : ThemeManager.ResourceBrush("BrushInk", WpfColor.FromRgb(0x15, 0x17, 0x1C)),
                    HorizontalAlignment = System.Windows.HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center,
                },
            };
            var btn = WrapButton(b, () => { if (!disabled) _state.Mode = m; });
            Grid.SetColumn(btn, col);
            segGrid.Children.Add(btn);
        }

        AddSeg(0, InputMode.DryRun, false);
        AddSeg(1, InputMode.Background, false);
        AddSeg(2, InputMode.Drive, !_state.DriveConsent);
        segTrack.Child = segGrid;
        rows.Add(MakeRow("Input mode", null, segTrack));

        // Speed slider
        var sliderPanel = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        sliderPanel.Children.Add(Caption("Careful"));
        var slider = new Slider
        {
            Minimum = 0,
            Maximum = 1,
            TickFrequency = 0.5,
            IsSnapToTickEnabled = true,
            Width = 140,
            Margin = new Thickness(8, 0, 8, 0),
            Value = _state.Speed,
            VerticalAlignment = VerticalAlignment.Center,
        };
        slider.ValueChanged += (_, e) => _state.Speed = e.NewValue;
        sliderPanel.Children.Add(slider);
        sliderPanel.Children.Add(Caption("Fast"));
        rows.Add(MakeRow("Speed", "Careful waits for the screen to settle after every step.", sliderPanel));

        rows.Add(MakeToggleRow("Show the buddy", null, _state.ShowBuddy, v => _state.ShowBuddy = v));
        rows.Add(MakeToggleRow("Follow my cursor when idle", null, _state.FollowCursor, v => _state.FollowCursor = v));

        var themeBox = new ComboBox { Width = 130, Height = 26 };
        themeBox.Items.Add("System");
        themeBox.Items.Add("Light");
        themeBox.Items.Add("Dark");
        themeBox.SelectedItem = _state.ThemeModeSetting.ToString();
        themeBox.SelectionChanged += (_, _) =>
        {
            if (themeBox.SelectedItem is string ts)
            {
                _state.ThemeModeSetting = SettingsStore.ParseTheme(ts);
            }
        };
        rows.Add(MakeRow("Appearance", null, themeBox));
        AddCard(rows);

        AddSafetyGroup();
        AddBrainGroup();
    }

    private void RenderSafety() => AddSafetyGroup();

    private void AddSafetyGroup()
    {
        AddGroupHeader("Safety");
        var rows = new List<UIElement>();
        rows.Add(MakeToggleRow("Confirm before sending, deleting or paying", null, _state.ConfirmRisky, v => _state.ConfirmRisky = v));

        var stepPanel = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        var minus = MiniStepButton("-", () => _state.Countdown -= 1);
        var val = new TextBlock
        {
            Text = $"{_state.Countdown} s",
            FontFamily = new System.Windows.Media.FontFamily("Cascadia Mono, Consolas"),
            FontSize = 12,
            Foreground = ThemeManager.ResourceBrush("BrushInk2", WpfColor.FromRgb(0x5A, 0x60, 0x6C)),
            Margin = new Thickness(10, 0, 10, 0),
            VerticalAlignment = VerticalAlignment.Center,
        };
        var plus = MiniStepButton("+", () => _state.Countdown += 1);
        stepPanel.Children.Add(minus);
        stepPanel.Children.Add(val);
        stepPanel.Children.Add(plus);
        rows.Add(MakeRow("Countdown", null, stepPanel));

        rows.Add(MakeToggleRow("Allow Drive mode", "Drive uses your real mouse and keyboard. Press Esc twice to stop.", _state.DriveConsent, v => _state.DriveConsent = v));
        rows.Add(MakeRow("Stop", null, new TextBlock { Text = "Esc twice, always on", FontSize = 12.5, Foreground = ThemeManager.ResourceBrush("BrushInk2", WpfColor.FromRgb(0x5A, 0x60, 0x6C)), VerticalAlignment = VerticalAlignment.Center }));
        AddCard(rows);
    }

    private void RenderModels()
    {
        AddBrainGroup();

        AddGroupHeader("API keys");
        var rows = new List<UIElement>();
        var picker = new ComboBox { Width = 220, Height = 28 };
        foreach (var acc in BrainLaunch.KeyAccounts) picker.Items.Add(acc);
        picker.SelectedItem = _selectedKeyAccount;
        picker.SelectionChanged += (_, _) =>
        {
            if (picker.SelectedItem is string s && s != _selectedKeyAccount)
            {
                _selectedKeyAccount = s;
                _replacingKey = false;
                Render();
            }
        };
        rows.Add(MakeRow("Key", null, picker));

        if (CredentialStore.Has(_selectedKeyAccount) && !_replacingKey)
        {
            var rep = new System.Windows.Controls.Button { Content = "Replace", Cursor = System.Windows.Input.Cursors.Hand };
            OnboardingWindow.ApplySecondaryStyle(rep);
            rep.Click += (_, _) => { _replacingKey = true; Render(); };
            rows.Add(MakeRow("Saved in Credential Manager", null, rep));
        }
        else
        {
            var panel = new StackPanel { Orientation = Orientation.Horizontal };
            var pwd = new PasswordBox { Width = 190, Height = 28, Padding = new Thickness(6, 3, 6, 3), Margin = new Thickness(0, 0, 8, 0) };
            var save = new System.Windows.Controls.Button { Content = "Save", Cursor = System.Windows.Input.Cursors.Hand };
            OnboardingWindow.ApplyPrimaryStyle(save);
            save.Click += (_, _) =>
            {
                var val = pwd.Password.Trim();
                if (val.Length == 0) return;
                if (CredentialStore.Save(val, _selectedKeyAccount))
                {
                    _replacingKey = false;
                    _state.BrainSettingsChanged();
                    Render();
                }
            };
            panel.Children.Add(pwd);
            panel.Children.Add(save);
            rows.Add(MakeRow("Paste the key", null, panel));
        }

        rows.Add(new TextBlock
        {
            Text = "Keys stay in Windows Credential Manager. Freefall hands them to the brain it starts on this PC; they are never written to files.",
            FontSize = 11.5,
            Foreground = ThemeManager.ResourceBrush("BrushInk2", WpfColor.FromRgb(0x5A, 0x60, 0x6C)),
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(12, 10, 12, 10),
        });
        AddCard(rows);
    }

    private void AddBrainGroup()
    {
        AddGroupHeader("Brain");
        var rows = new List<UIElement>();

        var urlRow = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        var dotColor = _state.Status switch
        {
            ConnectionStatus.Connected => ThemeManager.ResourceBrush("BrushLanded", WpfColor.FromRgb(0x1F, 0xA9, 0x71)),
            ConnectionStatus.Connecting => ThemeManager.ResourceBrush("BrushHold", WpfColor.FromRgb(0xF2, 0xA6, 0x00)),
            ConnectionStatus.Unreachable => ThemeManager.ResourceBrush("BrushCutaway", WpfColor.FromRgb(0xE3, 0x36, 0x5A)),
            _ => ThemeManager.ResourceBrush("BrushInk3", WpfColor.FromRgb(0x8C, 0x91, 0x9C)),
        };
        urlRow.Children.Add(new Ellipse { Width = 6, Height = 6, Fill = dotColor, Margin = new Thickness(0, 0, 6, 0), VerticalAlignment = VerticalAlignment.Center });
        var urlBox = new TextBox
        {
            Text = _state.BrainUrl,
            Width = 220,
            Height = 28,
            Padding = new Thickness(6, 3, 6, 3),
            FontFamily = new System.Windows.Media.FontFamily("Cascadia Mono, Consolas"),
            FontSize = 11.5,
            VerticalContentAlignment = VerticalAlignment.Center,
        };
        urlBox.KeyDown += (_, e) => { if (e.Key == Key.Enter) { _state.BrainUrl = urlBox.Text; _state.Connect(); } };
        urlBox.LostFocus += (_, _) => _state.BrainUrl = urlBox.Text;
        urlRow.Children.Add(urlBox);
        if (_state.Status == ConnectionStatus.Unreachable)
        {
            var retry = new System.Windows.Controls.Button { Content = "Retry", Margin = new Thickness(8, 0, 0, 0), Cursor = System.Windows.Input.Cursors.Hand };
            OnboardingWindow.ApplySecondaryStyle(retry);
            retry.Click += (_, _) => _state.Connect();
            urlRow.Children.Add(retry);
        }
        rows.Add(MakeRow("Brain", _state.BrainNote, urlRow));

        rows.Add(MakeToggleRow(
            "Start the brain automatically",
            "When nothing answers at a local brain URL, Freefall starts one with your model and keys.",
            _state.AutoStartBrain,
            v => _state.AutoStartBrain = v));

        var modelRow = new StackPanel { Orientation = Orientation.Horizontal };
        var provCombo = new ComboBox { Width = 116, Height = 28, Margin = new Thickness(0, 0, 8, 0) };
        foreach (var p in BrainLaunch.Providers) provCombo.Items.Add(p.Name);
        provCombo.SelectedItem = BrainLaunch.Provider(_state.Provider).Name;
        var modBox = new TextBox
        {
            Text = _state.Model,
            Width = 155,
            Height = 28,
            Padding = new Thickness(6, 3, 6, 3),
            FontFamily = new System.Windows.Media.FontFamily("Cascadia Mono, Consolas"),
            FontSize = 11.5,
            VerticalContentAlignment = VerticalAlignment.Center,
        };
        provCombo.SelectionChanged += (_, _) =>
        {
            if (provCombo.SelectedItem is string name && name != _state.Provider)
            {
                _state.Provider = name;
                _state.Model = BrainLaunch.Provider(name).DefaultModel;
                _state.BrainSettingsChanged();
            }
        };
        modBox.KeyDown += (_, e) => { if (e.Key == Key.Enter) { _state.Model = modBox.Text; _state.BrainSettingsChanged(); } };
        modBox.LostFocus += (_, _) => { if (modBox.Text != _state.Model) { _state.Model = modBox.Text; _state.BrainSettingsChanged(); } };
        modelRow.Children.Add(provCombo);
        modelRow.Children.Add(modBox);
        rows.Add(MakeRow("Provider and model", null, modelRow));
        AddCard(rows);
    }

    private void RenderVoice()
    {
        AddGroupHeader("Voice");
        AddCard([
            MakeRow("Microphone", null, new TextBlock { Text = MicStreamer.HasMicrophone ? "System default (ready)" : "No input device found", FontSize = 12.5, Foreground = ThemeManager.ResourceBrush("BrushInk2", WpfColor.FromRgb(0x5A, 0x60, 0x6C)) }),
            MakeRow("Format", null, new TextBlock { Text = "24 kHz mono, 40 ms chunks", FontFamily = new System.Windows.Media.FontFamily("Cascadia Mono, Consolas"), FontSize = 11.5, Foreground = ThemeManager.ResourceBrush("BrushInk2", WpfColor.FromRgb(0x5A, 0x60, 0x6C)) }),
            new TextBlock
            {
                Text = "The microphone opens only while you hold the talk keys or enable Live mode.",
                FontSize = 11.5,
                Foreground = ThemeManager.ResourceBrush("BrushInk2", WpfColor.FromRgb(0x5A, 0x60, 0x6C)),
                Margin = new Thickness(12, 10, 12, 10),
            },
        ]);
    }

    private void RenderShortcuts()
    {
        AddGroupHeader("Keys");
        var hkBox = new ComboBox { Width = 150, Height = 28 };
        foreach (TalkHotkey hk in Enum.GetValues<TalkHotkey>()) hkBox.Items.Add(hk.Label());
        hkBox.SelectedItem = _state.TalkHotkey.Label();
        hkBox.SelectionChanged += (_, _) =>
        {
            if (hkBox.SelectedItem is string s)
            {
                _state.TalkHotkey = s switch
                {
                    "Alt+Space" => TalkHotkey.AltSpace,
                    "Ctrl+Shift+Space" => TalkHotkey.CtrlShiftSpace,
                    _ => TalkHotkey.CtrlSpace,
                };
            }
        };

        AddCard([
            MakeRow("Push to talk", "Hold to record, release to send.", hkBox),
            MakeRow("Stop everything", null, KeyBadge("Esc Esc")),
            MakeRow("Confirm / cancel", null, new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Children = { KeyBadge("Enter"), new Border { Width = 6 }, KeyBadge("Esc") },
            }),
        ]);
    }

    private void RenderPrivacy()
    {
        AddGroupHeader("What the model sees");
        AddCard([
            MakeToggleRow(
                "Let the model see Freefall",
                "Off: the buddy, pills and popover are excluded from screen capture (WDA_EXCLUDEFROMCAPTURE).",
                _state.LetModelSeeFreefall,
                v => _state.LetModelSeeFreefall = v),
        ]);

        AddGroupHeader("Windows permissions");
        var micBtn = new System.Windows.Controls.Button { Content = "Open", Cursor = System.Windows.Input.Cursors.Hand };
        OnboardingWindow.ApplySecondaryStyle(micBtn);
        micBtn.Click += (_, _) =>
        {
            try { Process.Start(new ProcessStartInfo("ms-settings:privacy-microphone") { UseShellExecute = true }); } catch { }
        };
        AddCard([
            MakeRow("Screen Capture", "Win32 GDI BitBlt", new TextBlock { Text = "Ready", FontSize = 12, Foreground = ThemeManager.ResourceBrush("BrushLanded", WpfColor.FromRgb(0x1F, 0xA9, 0x71)) }),
            MakeRow("UI Automation", "System.Windows.Automation", new TextBlock { Text = "Ready", FontSize = 12, Foreground = ThemeManager.ResourceBrush("BrushLanded", WpfColor.FromRgb(0x1F, 0xA9, 0x71)) }),
            MakeRow("Microphone", null, micBtn),
        ]);
    }

    private void RenderAbout()
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(14) };
        row.Children.Add(new DropMarkControl { Width = 36, Height = 36, Margin = new Thickness(0, 0, 14, 0) });
        row.Children.Add(new StackPanel
        {
            VerticalAlignment = VerticalAlignment.Center,
            Children =
            {
                new TextBlock { Text = "Freefall", FontSize = 16, FontWeight = FontWeights.SemiBold, Foreground = ThemeManager.ResourceBrush("BrushInk", WpfColor.FromRgb(0x15, 0x17, 0x1C)) },
                new TextBlock { Text = $"Version {FreefallConstants.Version}. Open source, model-agnostic. Windows native client.", FontSize = 12, Foreground = ThemeManager.ResourceBrush("BrushInk2", WpfColor.FromRgb(0x5A, 0x60, 0x6C)), Margin = new Thickness(0, 2, 0, 0) },
            },
        });
        AddCard([row]);
    }

    private void AddGroupHeader(string title)
    {
        DetailStack.Children.Add(new TextBlock
        {
            Text = title,
            FontSize = 11.5,
            FontWeight = FontWeights.SemiBold,
            Foreground = ThemeManager.ResourceBrush("BrushInk3", WpfColor.FromRgb(0x8C, 0x91, 0x9C)),
            Margin = new Thickness(4, DetailStack.Children.Count == 0 ? 4 : 14, 0, 6),
        });
    }

    private void AddCard(IReadOnlyList<UIElement> items)
    {
        var stack = new StackPanel();
        for (var i = 0; i < items.Count; i++)
        {
            stack.Children.Add(items[i]);
            if (i < items.Count - 1)
            {
                stack.Children.Add(new WpfShapes.Rectangle
                {
                    Height = 1,
                    Fill = ThemeManager.ResourceBrush("BrushHairline", WpfColor.FromArgb(26, 21, 23, 28)),
                    Margin = new Thickness(12, 0, 12, 0),
                });
            }
        }
        DetailStack.Children.Add(new Border
        {
            CornerRadius = new CornerRadius(10),
            Background = ThemeManager.ResourceBrush("BrushSurfaceSunken", WpfColor.FromRgb(0xF2, 0xF3, 0xF5)),
            BorderBrush = ThemeManager.ResourceBrush("BrushHairline", WpfColor.FromArgb(26, 21, 23, 28)),
            BorderThickness = new Thickness(0.8),
            Child = stack,
        });
    }

    private static UIElement MakeRow(string label, string? subtitle, UIElement control)
    {
        var g = new Grid { Margin = new Thickness(12, 10, 12, 10) };
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var left = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 12, 0) };
        left.Children.Add(new TextBlock
        {
            Text = label,
            FontSize = 13,
            Foreground = ThemeManager.ResourceBrush("BrushInk", WpfColor.FromRgb(0x15, 0x17, 0x1C)),
        });
        if (!string.IsNullOrEmpty(subtitle))
        {
            left.Children.Add(new TextBlock
            {
                Text = subtitle,
                FontSize = 11.5,
                Foreground = ThemeManager.ResourceBrush("BrushInk2", WpfColor.FromRgb(0x5A, 0x60, 0x6C)),
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 2, 0, 0),
            });
        }
        Grid.SetColumn(left, 0);
        g.Children.Add(left);

        if (control is FrameworkElement fe) fe.VerticalAlignment = VerticalAlignment.Center;
        Grid.SetColumn(control, 1);
        g.Children.Add(control);
        return g;
    }

    private static UIElement MakeToggleRow(string label, string? subtitle, bool value, Action<bool> onChanged)
    {
        var toggle = new ToggleButton { IsChecked = value, Cursor = System.Windows.Input.Cursors.Hand };
        var tpl = new ControlTemplate(typeof(ToggleButton));
        var track = new FrameworkElementFactory(typeof(Border), "Track");
        track.SetValue(Border.WidthProperty, 32.0);
        track.SetValue(Border.HeightProperty, 19.0);
        track.SetValue(Border.CornerRadiusProperty, new CornerRadius(9.5));
        track.SetValue(Border.PaddingProperty, new Thickness(1));
        track.SetResourceReference(Border.BackgroundProperty, "BrushPillFill");

        var knob = new FrameworkElementFactory(typeof(Ellipse), "Knob");
        knob.SetValue(Ellipse.WidthProperty, 17.0);
        knob.SetValue(Ellipse.HeightProperty, 17.0);
        knob.SetValue(Ellipse.FillProperty, System.Windows.Media.Brushes.White);
        knob.SetValue(HorizontalAlignmentProperty, System.Windows.HorizontalAlignment.Left);
        track.AppendChild(knob);
        tpl.VisualTree = track;

        var trig = new Trigger { Property = ToggleButton.IsCheckedProperty, Value = true };
        var setterBg = new Setter(Border.BackgroundProperty, null, "Track")
        {
            Value = ThemeManager.ResourceBrush("BrushCanopy", WpfColor.FromRgb(0xFF, 0x62, 0x33)),
        };
        trig.Setters.Add(setterBg);
        trig.Setters.Add(new Setter(HorizontalAlignmentProperty, System.Windows.HorizontalAlignment.Right, "Knob"));
        tpl.Triggers.Add(trig);

        toggle.Template = tpl;
        toggle.Click += (_, _) => onChanged(toggle.IsChecked == true);
        return MakeRow(label, subtitle, toggle);
    }

    private static UIElement KeyBadge(string text) => new Border
    {
        Height = 22,
        Padding = new Thickness(8, 0, 8, 0),
        CornerRadius = new CornerRadius(5),
        Background = ThemeManager.ResourceBrush("BrushSurface", System.Windows.Media.Colors.White),
        BorderBrush = ThemeManager.ResourceBrush("BrushHairlineStrong", WpfColor.FromArgb(40, 21, 23, 28)),
        BorderThickness = new Thickness(0.8),
        Child = new TextBlock
        {
            Text = text,
            FontFamily = new System.Windows.Media.FontFamily("Cascadia Mono, Consolas"),
            FontSize = 11,
            Foreground = ThemeManager.ResourceBrush("BrushInk2", WpfColor.FromRgb(0x5A, 0x60, 0x6C)),
            VerticalAlignment = VerticalAlignment.Center,
        },
    };

    private static TextBlock Caption(string text) => new()
    {
        Text = text,
        FontSize = 11,
        Foreground = ThemeManager.ResourceBrush("BrushInk3", WpfColor.FromRgb(0x8C, 0x91, 0x9C)),
        VerticalAlignment = VerticalAlignment.Center,
    };

    private static System.Windows.Controls.Button MiniStepButton(string text, Action click)
    {
        var b = new Border
        {
            Width = 24,
            Height = 24,
            CornerRadius = new CornerRadius(6),
            Background = ThemeManager.ResourceBrush("BrushSurface", System.Windows.Media.Colors.White),
            BorderBrush = ThemeManager.ResourceBrush("BrushHairlineStrong", WpfColor.FromArgb(40, 21, 23, 28)),
            BorderThickness = new Thickness(0.8),
            Child = new TextBlock
            {
                Text = text,
                FontSize = 13,
                FontWeight = FontWeights.SemiBold,
                Foreground = ThemeManager.ResourceBrush("BrushInk", WpfColor.FromRgb(0x15, 0x17, 0x1C)),
                HorizontalAlignment = System.Windows.HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
            },
        };
        return WrapButton(b, click);
    }

    private static System.Windows.Controls.Button WrapButton(UIElement visual, Action onClick)
    {
        var btn = new System.Windows.Controls.Button { Cursor = System.Windows.Input.Cursors.Hand };
        var tpl = new ControlTemplate(typeof(System.Windows.Controls.Button));
        tpl.VisualTree = new FrameworkElementFactory(typeof(ContentPresenter));
        btn.Template = tpl;
        btn.Content = visual;
        btn.Click += (_, _) => onClick();
        return btn;
    }

    private void OnHeaderDrag(object sender, MouseButtonEventArgs e)
    {
        if (e.LeftButton == MouseButtonState.Pressed) DragMove();
    }

    private void OnCloseClick(object sender, RoutedEventArgs e) => Close();
}
