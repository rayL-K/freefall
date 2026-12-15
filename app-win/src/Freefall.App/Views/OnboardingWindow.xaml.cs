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
using Freefall.App.Services;
using Freefall.App.Theme;
using Freefall.App.ViewModels;
using Freefall.Client;
using Freefall.Core;
using Freefall.Core.Localization;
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
    private bool _suppressLang;

    public OnboardingWindow(AppState state, Action onFinished, PageStep initialPage = PageStep.Microphone)
    {
        _state = state;
        _onFinished = onFinished;
        _page = initialPage;
        InitializeComponent();

        PopulateLangCombo();
        PopulateProviderCombo();
        ModelBox.Text = _state.Model;

        ApplyPrimaryStyle(MicContinueBtn);
        ApplySecondaryStyle(OpenMicSettingsBtn);
        ApplySecondaryStyle(SaveKeyBtn);
        ApplyPrimaryStyle(ModelContinueBtn);
        ApplyPrimaryStyle(RunDryRunBtn);
        ApplyPrimaryStyle(DryRunNextBtn);
        ApplySecondaryStyle(DryRunSkipBtn);
        ApplyPrimaryStyle(FinishBtn);

        _state.PropertyChanged += OnStateChanged;
        Loc.LanguageChanged += OnLanguageChanged;
        Closed += (_, _) =>
        {
            _state.PropertyChanged -= OnStateChanged;
            Loc.LanguageChanged -= OnLanguageChanged;
        };
        RenderPage();
    }

    private void PopulateLangCombo()
    {
        _suppressLang = true;
        LangCombo.Items.Clear();
        var options = new ComboOption<AppLanguage>[]
        {
            new(AppLanguage.System, Loc.T("Lang.System")),
            new(AppLanguage.ZhHans, Loc.T("Lang.ZhHans")),
            new(AppLanguage.ZhHant, Loc.T("Lang.ZhHant")),
            new(AppLanguage.En, Loc.T("Lang.En")),
        };
        foreach (var opt in options) LangCombo.Items.Add(opt);
        LangCombo.SelectedItem = options.FirstOrDefault(o => o.Value == _state.LanguageSetting) ?? options[0];
        _suppressLang = false;
    }

    private void PopulateProviderCombo()
    {
        _suppressCombo = true;
        ProviderCombo.Items.Clear();
        var chosen = BrainLaunch.Provider(_state.Provider).Name;
        ComboOption<string>? match = null;
        foreach (var p in BrainLaunch.Providers)
        {
            var opt = new ComboOption<string>(p.Name, LocalizationCatalog.ProviderDisplayName(Loc.Current, p.Name));
            ProviderCombo.Items.Add(opt);
            if (p.Name == chosen) match = opt;
        }
        ProviderCombo.SelectedItem = match;
        _suppressCombo = false;
    }

    private void OnLanguageChanged()
    {
        PopulateLangCombo();
        PopulateProviderCombo();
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
                TitleText.Text = Loc.T("Onboarding.Mic.Title");
                BodyText.Text = Loc.T("Onboarding.Mic.Body");
                var hasMic = MicStreamer.HasMicrophone;
                MicCheckDot.Fill = hasMic
                    ? ThemeManager.ResourceBrush("BrushLanded", WpfColor.FromRgb(0x1F, 0xA9, 0x71))
                    : ThemeManager.ResourceBrush("BrushHold", WpfColor.FromRgb(0xF2, 0xA6, 0x00));
                MicStatusText.Text = hasMic
                    ? Loc.T("Onboarding.Mic.Ready")
                    : Loc.T("Onboarding.Mic.Missing");
                break;

            case PageStep.Model:
                TitleText.Text = Loc.T("Onboarding.Model.Title");
                BodyText.Text = Loc.T("Onboarding.Model.Body");
                var chosen = BrainLaunch.Provider(_state.Provider);
                _suppressCombo = true;
                for (var i = 0; i < ProviderCombo.Items.Count; i++)
                {
                    if (ProviderCombo.Items[i] is ComboOption<string> opt && opt.Value == chosen.Name)
                    {
                        ProviderCombo.SelectedIndex = i;
                        break;
                    }
                }
                if (ModelBox.Text != _state.Model) ModelBox.Text = _state.Model;
                _suppressCombo = false;

                KeyHintText.Text = LocalizationCatalog.ProviderKeyHint(Loc.Current, chosen.Vendor);
                if (chosen.KeyAccount is { } acc)
                {
                    KeyRow.Visibility = Visibility.Visible;
                    var hasKey = CredentialStore.Has(acc);
                    KeySavedRow.Visibility = hasKey ? Visibility.Visible : Visibility.Collapsed;
                    KeyInputRow.Visibility = hasKey ? Visibility.Collapsed : Visibility.Visible;
                    KeySavedText.Text = Loc.F("Onboarding.Model.KeySaved", acc);
                    UseDemoLink.Visibility = hasKey ? Visibility.Collapsed : Visibility.Visible;
                }
                else
                {
                    KeyRow.Visibility = Visibility.Collapsed;
                    UseDemoLink.Visibility = Visibility.Collapsed;
                }
                break;

            case PageStep.TryIt:
                TitleText.Text = Loc.T("Onboarding.Try.Title");
                BodyText.Text = Loc.T("Onboarding.Try.Body");
                switch (_state.DemoState)
                {
                    case DemoRunState.Idle:
                        DryRunStatusText.Text = Loc.F("Onboarding.Try.ModelLine", _state.ProviderSpec);
                        RunDryRunBtn.Visibility = Visibility.Visible;
                        RunDryRunBtn.Content = Loc.T("Onboarding.Try.Run");
                        ApplyPrimaryStyle(RunDryRunBtn);
                        RunDryRunBtn.IsEnabled = true;
                        DryRunNextBtn.Visibility = Visibility.Collapsed;
                        break;
                    case DemoRunState.Running:
                        DryRunStatusText.Text = _state.BrainNote ?? (_state.Status == ConnectionStatus.Connected
                            ? Loc.T("Onboarding.Try.Planning")
                            : Loc.T("Onboarding.Try.Connecting"));
                        RunDryRunBtn.Content = Loc.T("Onboarding.Try.Run");
                        ApplyPrimaryStyle(RunDryRunBtn);
                        RunDryRunBtn.IsEnabled = false;
                        break;
                    case DemoRunState.Done:
                        DryRunStatusText.Text = _state.DemoResultText;
                        RunDryRunBtn.Content = Loc.T("Onboarding.Try.RunAgain");
                        RunDryRunBtn.IsEnabled = true;
                        ApplySecondaryStyle(RunDryRunBtn);
                        DryRunNextBtn.Visibility = Visibility.Visible;
                        break;
                    case DemoRunState.Failed:
                        DryRunStatusText.Text = _state.DemoResultText;
                        RunDryRunBtn.Content = Loc.T("Onboarding.Try.Run");
                        ApplyPrimaryStyle(RunDryRunBtn);
                        RunDryRunBtn.IsEnabled = true;
                        DryRunNextBtn.Visibility = Visibility.Collapsed;
                        break;
                }
                break;

            case PageStep.SayHi:
                TitleText.Text = Loc.T("Onboarding.SayHi.Title");
                BodyText.Text = Loc.F("Onboarding.SayHi.Body", _state.TalkHotkeyLabel);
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
            Text = Loc.F("Onboarding.StepOf", (int)_page + 1),
            FontFamily = new System.Windows.Media.FontFamily(Loc.UiFontFamilyName),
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
                            Text = LocalizationCatalog.ProviderDisplayName(Loc.Current, name),
                            FontFamily = new System.Windows.Media.FontFamily(Loc.UiFontFamilyName),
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
                                Text = Loc.T("Onboarding.DryRunBadge"),
                                FontFamily = new System.Windows.Media.FontFamily(Loc.UiFontFamilyName),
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
        cp.SetResourceReference(TextElement.FontFamilyProperty, "FontUi");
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
        cp.SetResourceReference(TextElement.FontFamilyProperty, "FontUi");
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

    private void OnLangChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_suppressLang || LangCombo.SelectedItem is not ComboOption<AppLanguage> opt) return;
        _state.LanguageSetting = opt.Value;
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
        if (_suppressCombo || ProviderCombo.SelectedItem is not ComboOption<string> opt) return;
        _state.Provider = opt.Value;
        _state.Model = BrainLaunch.Provider(opt.Value).DefaultModel;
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
