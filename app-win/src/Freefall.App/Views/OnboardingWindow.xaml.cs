using System.ComponentModel;
using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Shapes;
using Freefall.App.Controls;
using Freefall.App.Theme;
using Freefall.App.ViewModels;
using Freefall.Client;
using Freefall.Core;
using WpfColor = System.Windows.Media.Color;
using WpfPoint = System.Windows.Point;
using WpfShapes = System.Windows.Shapes;

namespace Freefall.App.Views;

public partial class OnboardingWindow : Window
{
    public enum PageStep
    {
        Microphone = 0,
        Model = 1,
        TryIt = 2,
        SayHi = 3,
    }

    private readonly AppState _state;
    private readonly Action _onFinished;
    private PageStep _page;
    private bool _suppressCombo;

    public OnboardingWindow(AppState state, Action onFinished, PageStep initialPage = PageStep.Microphone)
    {
        _state = state;
        _onFinished = onFinished;
        _page = initialPage;
        InitializeComponent();

        _suppressCombo = true;
        foreach (var p in BrainLaunch.Providers)
        {
            ProviderCombo.Items.Add(p.Name);
        }
        ProviderCombo.SelectedItem = BrainLaunch.Provider(_state.Provider).Name;
        ModelBox.Text = _state.Model;
        _suppressCombo = false;

        ApplyPrimaryStyle(MicContinueBtn);
        ApplySecondaryStyle(OpenMicSettingsBtn);
        ApplySecondaryStyle(SaveKeyBtn);
        ApplyPrimaryStyle(ModelContinueBtn);
        ApplyPrimaryStyle(RunDryRunBtn);
        ApplyPrimaryStyle(DryRunNextBtn);
        ApplySecondaryStyle(DryRunSkipBtn);
        ApplyPrimaryStyle(FinishBtn);

        _state.PropertyChanged += OnStateChanged;
        RenderPage();
    }

    private void OnStateChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(AppState.DemoState) or nameof(AppState.DemoResultText) or nameof(AppState.Listening))
        {
            RenderPage();
        }
    }

    private void RenderPage()
    {
        RenderProgress();
        RenderArt();

        StepMicPanel.Visibility = _page == PageStep.Microphone ? Visibility.Visible : Visibility.Collapsed;
        StepModelPanel.Visibility = _page == PageStep.Model ? Visibility.Visible : Visibility.Collapsed;
        StepTryPanel.Visibility = _page == PageStep.TryIt ? Visibility.Visible : Visibility.Collapsed;
        StepSayHiPanel.Visibility = _page == PageStep.SayHi ? Visibility.Visible : Visibility.Collapsed;

        switch (_page)
        {
            case PageStep.Microphone:
                TitleText.Text = "Let Freefall hear you";
                BodyText.Text = "Freefall listens only while you hold the talk keys. Audio goes to the model you pick and nowhere else.";
                var hasMic = MicStreamer.HasMicrophone;
                MicCheckDot.Fill = hasMic
                    ? ThemeManager.ResourceBrush("BrushLanded", WpfColor.FromRgb(0x1F, 0xA9, 0x71))
                    : ThemeManager.ResourceBrush("BrushHold", WpfColor.FromRgb(0xF2, 0xA6, 0x00));
                MicStatusText.Text = hasMic
                    ? "Microphone device detected and ready."
                    : "No microphone detected yet. You can still type commands or open Windows Microphone privacy settings.";
                break;

            case PageStep.Model:
                TitleText.Text = "Pick a model";
                BodyText.Text = "Any provider works. Your key goes to Windows Credential Manager and is handed only to the local brain.";
                var chosen = BrainLaunch.Provider(_state.Provider);
                _suppressCombo = true;
                ProviderCombo.SelectedItem = chosen.Name;
                if (ModelBox.Text != _state.Model) ModelBox.Text = _state.Model;
                _suppressCombo = false;

                KeyHintText.Text = chosen.KeyHint;
                if (chosen.KeyAccount is { } acc)
                {
                    KeyRow.Visibility = Visibility.Visible;
                    var hasKey = CredentialStore.Has(acc);
                    KeySavedRow.Visibility = hasKey ? Visibility.Visible : Visibility.Collapsed;
                    KeyInputRow.Visibility = hasKey ? Visibility.Collapsed : Visibility.Visible;
                    KeySavedText.Text = $"{acc} saved in Credential Manager";
                    UseDemoLink.Visibility = hasKey ? Visibility.Collapsed : Visibility.Visible;
                }
                else
                {
                    KeyRow.Visibility = Visibility.Collapsed;
                    UseDemoLink.Visibility = Visibility.Collapsed;
                }
                break;

            case PageStep.TryIt:
                TitleText.Text = "Try a dry run";
                BodyText.Text = "Freefall looks at your screen and plans its steps. Dry run: it shows where it would act and clicks nothing.";
                switch (_state.DemoState)
                {
                    case DemoRunState.Idle:
                        DryRunStatusText.Text = $"Model: {_state.ProviderSpec}";
                        RunDryRunBtn.Visibility = Visibility.Visible;
                        RunDryRunBtn.IsEnabled = true;
                        DryRunNextBtn.Visibility = Visibility.Collapsed;
                        break;
                    case DemoRunState.Running:
                        DryRunStatusText.Text = _state.BrainNote ?? (_state.Status == ConnectionStatus.Connected ? "Planning on your screen..." : "Connecting to brain...");
                        RunDryRunBtn.IsEnabled = false;
                        break;
                    case DemoRunState.Done:
                        DryRunStatusText.Text = _state.DemoResultText;
                        RunDryRunBtn.Content = "Run again";
                        RunDryRunBtn.IsEnabled = true;
                        ApplySecondaryStyle(RunDryRunBtn);
                        DryRunNextBtn.Visibility = Visibility.Visible;
                        break;
                    case DemoRunState.Failed:
                        DryRunStatusText.Text = _state.DemoResultText;
                        RunDryRunBtn.IsEnabled = true;
                        DryRunNextBtn.Visibility = Visibility.Collapsed;
                        break;
                }
                break;

            case PageStep.SayHi:
                TitleText.Text = "Say hi";
                BodyText.Text = $"Hold {_state.TalkHotkeyLabel} and say hello. Let go when you are done.";
                CapModText.Text = _state.TalkHotkey switch
                {
                    TalkHotkey.AltSpace => "Alt",
                    TalkHotkey.CtrlShiftSpace => "Ctrl+Shift",
                    _ => "Ctrl",
                };
                var lit = _state.Listening;
                var borderBrush = lit
                    ? ThemeManager.ResourceBrush("BrushCanopy", WpfColor.FromRgb(0xFF, 0x62, 0x33))
                    : ThemeManager.ResourceBrush("BrushHairlineStrong", WpfColor.FromArgb(40, 21, 23, 28));
                CapMod.BorderBrush = borderBrush;
                CapSpace.BorderBrush = borderBrush;
                CapMod.BorderThickness = new Thickness(lit ? 1.5 : 1);
                CapSpace.BorderThickness = new Thickness(lit ? 1.5 : 1);
                break;
        }
    }

    private void RenderProgress()
    {
        ProgressRow.Children.Clear();
        for (var i = 0; i < 4; i++)
        {
            var pill = new Border
            {
                Width = 18,
                Height = 3,
                CornerRadius = new CornerRadius(1.5),
                Margin = new Thickness(0, 0, 4, 0),
                VerticalAlignment = VerticalAlignment.Center,
                Background = i == (int)_page
                    ? ThemeManager.ResourceBrush("BrushCanopy", WpfColor.FromRgb(0xFF, 0x62, 0x33))
                    : i < (int)_page
                        ? new SolidColorBrush(WpfColor.FromArgb(128, 0xFF, 0x62, 0x33))
                        : ThemeManager.ResourceBrush("BrushHairlineStrong", WpfColor.FromArgb(40, 21, 23, 28)),
            };
            ProgressRow.Children.Add(pill);
        }
        ProgressRow.Children.Add(new TextBlock
        {
            Text = $"Step {(int)_page + 1} of 4",
            FontSize = 11,
            FontWeight = FontWeights.Medium,
            Foreground = ThemeManager.ResourceBrush("BrushInk3", WpfColor.FromRgb(0x8C, 0x91, 0x9C)),
            Margin = new Thickness(6, 0, 0, 0),
            VerticalAlignment = VerticalAlignment.Center,
        });
    }

    private void RenderArt()
    {
        ArtStage.Children.Clear();
        switch (_page)
        {
            case PageStep.Microphone:
                for (var i = 0; i < 3; i++)
                {
                    var d = 70 + i * 32;
                    ArtStage.Children.Add(new Ellipse
                    {
                        Width = d,
                        Height = d,
                        Stroke = new SolidColorBrush(WpfColor.FromArgb((byte)(90 - i * 25), 0xFF, 0x62, 0x33)),
                        StrokeThickness = 2,
                    });
                }
                ArtStage.Children.Add(new DropMarkControl { Width = 54, Height = 54 });
                break;

            case PageStep.Model:
            {
                var canvas = new Canvas { Width = 540, Height = 185 };
                var chosen = BrainLaunch.Provider(_state.Provider).Name;
                var chips = new (string Name, double X, double Y)[]
                {
                    ("Local", 238, 22),
                    ("OpenRouter", 104, 52),
                    ("Anthropic", 342, 52),
                    ("OpenAI", 184, 92),
                    ("Gemini", 386, 92),
                };
                foreach (var (name, x, y) in chips)
                {
                    var on = name == chosen;
                    var b = new Border
                    {
                        Height = 28,
                        Padding = new Thickness(12, 0, 12, 0),
                        CornerRadius = new CornerRadius(14),
                        Background = new SolidColorBrush(WpfColor.FromArgb(on ? (byte)255 : (byte)185, 255, 255, 255)),
                        BorderBrush = on ? new SolidColorBrush(WpfColor.FromRgb(0xFF, 0x62, 0x33)) : System.Windows.Media.Brushes.Transparent,
                        BorderThickness = new Thickness(on ? 2 : 0),
                        Child = new TextBlock
                        {
                            Text = name,
                            FontSize = 12,
                            FontWeight = FontWeights.SemiBold,
                            Foreground = new SolidColorBrush(WpfColor.FromArgb(200, 0, 0, 0)),
                            VerticalAlignment = VerticalAlignment.Center,
                        },
                    };
                    Canvas.SetLeft(b, x);
                    Canvas.SetTop(b, y);
                    canvas.Children.Add(b);
                }
                var drop = new DropMarkControl { Width = 44, Height = 44 };
                Canvas.SetLeft(drop, 248);
                Canvas.SetTop(drop, 122);
                canvas.Children.Add(drop);
                ArtStage.Children.Add(canvas);
                break;
            }

            case PageStep.TryIt:
            {
                var card = new Border
                {
                    Width = 200,
                    Height = 116,
                    CornerRadius = new CornerRadius(8),
                    Background = new SolidColorBrush(WpfColor.FromArgb(225, 255, 255, 255)),
                    Effect = new DropShadowEffect { Color = System.Windows.Media.Colors.Black, Opacity = 0.14, BlurRadius = 12, ShadowDepth = 4, Direction = 270 },
                    Child = new Grid
                    {
                        Children =
                        {
                            new TextBlock
                            {
                                Text = "DRY RUN",
                                FontSize = 10,
                                FontWeight = FontWeights.Bold,
                                Foreground = new SolidColorBrush(WpfColor.FromRgb(0xFF, 0x62, 0x33)),
                                Margin = new Thickness(12, 10, 0, 0),
                            },
                            new Ellipse
                            {
                                Width = 40,
                                Height = 40,
                                Stroke = new SolidColorBrush(WpfColor.FromRgb(0xFF, 0x62, 0x33)),
                                StrokeThickness = 2,
                                StrokeDashArray = [3, 2],
                                Margin = new Thickness(60, 20, 0, 0),
                            },
                        },
                    },
                };
                ArtStage.Children.Add(card);
                ArtStage.Children.Add(new DropMarkControl { Width = 42, Height = 42, Margin = new Thickness(86, 48, 0, 0) });
                break;
            }

            case PageStep.SayHi:
                for (var i = 0; i < 2; i++)
                {
                    var d = 88 + i * 36;
                    ArtStage.Children.Add(new Ellipse
                    {
                        Width = d,
                        Height = d,
                        Stroke = new SolidColorBrush(WpfColor.FromArgb((byte)(80 - i * 30), 0xFF, 0x62, 0x33)),
                        StrokeThickness = 2,
                    });
                }
                ArtStage.Children.Add(new DropMarkControl { Width = 54, Height = 54 });
                break;
        }
    }

    public static void ApplyPrimaryStyle(System.Windows.Controls.Button btn)
    {
        var tpl = new ControlTemplate(typeof(System.Windows.Controls.Button));
        var border = new FrameworkElementFactory(typeof(Border));
        border.SetValue(Border.HeightProperty, 30.0);
        border.SetValue(Border.PaddingProperty, new Thickness(14, 0, 14, 0));
        border.SetValue(Border.CornerRadiusProperty, new CornerRadius(7));
        border.SetValue(Border.BackgroundProperty, new LinearGradientBrush(
            WpfColor.FromRgb(0xFF, 0x8F, 0x61), WpfColor.FromRgb(0xFF, 0x62, 0x33), new WpfPoint(0.5, 0), new WpfPoint(0.5, 1)));
        border.SetValue(Border.EffectProperty, new DropShadowEffect { Color = WpfColor.FromRgb(0xFF, 0x62, 0x33), Opacity = 0.35, BlurRadius = 8, ShadowDepth = 2, Direction = 270 });

        var cp = new FrameworkElementFactory(typeof(ContentPresenter));
        cp.SetValue(HorizontalAlignmentProperty, System.Windows.HorizontalAlignment.Center);
        cp.SetValue(VerticalAlignmentProperty, VerticalAlignment.Center);
        cp.SetValue(TextElement.ForegroundProperty, System.Windows.Media.Brushes.White);
        cp.SetValue(TextElement.FontSizeProperty, 12.5);
        cp.SetValue(TextElement.FontWeightProperty, FontWeights.SemiBold);
        border.AppendChild(cp);
        tpl.VisualTree = border;
        btn.Template = tpl;
    }

    public static void ApplySecondaryStyle(System.Windows.Controls.Button btn)
    {
        var tpl = new ControlTemplate(typeof(System.Windows.Controls.Button));
        var border = new FrameworkElementFactory(typeof(Border));
        border.SetValue(Border.HeightProperty, 30.0);
        border.SetValue(Border.PaddingProperty, new Thickness(14, 0, 14, 0));
        border.SetValue(Border.CornerRadiusProperty, new CornerRadius(7));
        border.SetResourceReference(Border.BackgroundProperty, "BrushSurface");
        border.SetResourceReference(Border.BorderBrushProperty, "BrushHairlineStrong");
        border.SetValue(Border.BorderThicknessProperty, new Thickness(1));

        var cp = new FrameworkElementFactory(typeof(ContentPresenter));
        cp.SetValue(HorizontalAlignmentProperty, System.Windows.HorizontalAlignment.Center);
        cp.SetValue(VerticalAlignmentProperty, VerticalAlignment.Center);
        cp.SetResourceReference(TextElement.ForegroundProperty, "BrushInk");
        cp.SetValue(TextElement.FontSizeProperty, 12.5);
        cp.SetValue(TextElement.FontWeightProperty, FontWeights.Medium);
        border.AppendChild(cp);
        tpl.VisualTree = border;
        btn.Template = tpl;
    }

    private void OnHeaderDrag(object sender, MouseButtonEventArgs e)
    {
        if (e.LeftButton == MouseButtonState.Pressed) DragMove();
    }

    private void OnCloseClick(object sender, RoutedEventArgs e)
    {
        _state.Onboarded = true;
        Close();
        _onFinished();
    }

    private void OnNextClick(object sender, RoutedEventArgs e)
    {
        if ((int)_page < 3)
        {
            _page = (PageStep)((int)_page + 1);
            RenderPage();
        }
    }

    private void OnOpenMicSettingsClick(object sender, RoutedEventArgs e)
    {
        try
        {
            Process.Start(new ProcessStartInfo("ms-settings:privacy-microphone") { UseShellExecute = true });
        }
        catch { }
    }

    private void OnProviderChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_suppressCombo || ProviderCombo.SelectedItem is not string name) return;
        _state.Provider = name;
        _state.Model = BrainLaunch.Provider(name).DefaultModel;
        KeyPasswordBox.Password = "";
        RenderPage();
    }

    private void OnModelTextChanged(object sender, TextChangedEventArgs e)
    {
        if (_suppressCombo) return;
        _state.Model = ModelBox.Text;
    }

    private void OnSaveKeyClick(object sender, RoutedEventArgs e)
    {
        var acc = BrainLaunch.Provider(_state.Provider).KeyAccount;
        var val = KeyPasswordBox.Password.Trim();
        if (acc is null || val.Length == 0) return;
        if (CredentialStore.Save(val, acc))
        {
            KeyPasswordBox.Password = "";
            _state.BrainSettingsChanged();
            RenderPage();
        }
    }

    private void OnReplaceKeyClick(object sender, RoutedEventArgs e)
    {
        var acc = BrainLaunch.Provider(_state.Provider).KeyAccount;
        if (acc is null) return;
        CredentialStore.Delete(acc);
        RenderPage();
    }

    private void OnUseDemoClick(object sender, RoutedEventArgs e)
    {
        _state.Provider = "Demo";
        _state.Model = "demo";
        RenderPage();
    }

    private void OnRunDemoClick(object sender, RoutedEventArgs e) => _state.RunDemo();

    private void OnFinishClick(object sender, RoutedEventArgs e)
    {
        _state.Onboarded = true;
        Close();
        _onFinished();
    }
}
