using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Freefall.App.Services;
using Freefall.App.Theme;
using Freefall.App.ViewModels;
using Freefall.App.Views;
using Freefall.Core.Localization;
using WpfPoint = System.Windows.Point;
using WpfRect = System.Windows.Rect;
using WpfSize = System.Windows.Size;

namespace Freefall.App;

/// <summary>
/// Off-screen screenshot renderer for automated UI inspection:
///   Freefall.exe --shot popover|onboarding|settings|history [--theme light|dark] [--page model|tryit|sayhi] --out PATH
/// </summary>
public static class Shots
{
    public static int Run(string[] args)
    {
        string target = "popover";
        string theme = "light";
        string lang = "system";
        string? outPath = null;
        var page = OnboardingWindow.PageStep.Model;

        for (var i = 0; i < args.Length; i++)
        {
            switch (args[i])
            {
                case "--shot" when i + 1 < args.Length:
                    target = args[++i].ToLowerInvariant();
                    break;
                case "--theme" when i + 1 < args.Length:
                    theme = args[++i].ToLowerInvariant();
                    break;
                case "--lang" when i + 1 < args.Length:
                    lang = args[++i];
                    break;
                case "--out" when i + 1 < args.Length:
                    outPath = args[++i];
                    break;
                case "--page" when i + 1 < args.Length:
                    page = args[++i].ToLowerInvariant() switch
                    {
                        "mic" or "microphone" => OnboardingWindow.PageStep.Microphone,
                        "model" => OnboardingWindow.PageStep.Model,
                        "try" or "tryit" => OnboardingWindow.PageStep.TryIt,
                        "sayhi" => OnboardingWindow.PageStep.SayHi,
                        _ => OnboardingWindow.PageStep.Model,
                    };
                    break;
            }
        }

        ThemeManager.ApplyDark(theme == "dark");
        Loc.Apply(LocalizationCatalog.ParseSetting(lang));
        var state = AppState.CreateSample();
        outPath ??= Path.Combine(Path.GetTempPath(), $"freefall-shot-{target}-{theme}.png");

        Window win = target switch
        {
            "onboarding" => new OnboardingWindow(state, () => { }, page),
            "settings" => new SettingsWindow(state),
            "history" => new HistoryWindow(state),
            _ => new PopoverWindow(state, () => { }, () => { }, () => { }) { AllowDeactivateHide = false },
        };

        var root = (FrameworkElement)win.Content;
        win.Content = null; // detach from Window so Measure/Arrange renders off-screen cleanly
        var measureSize = target == "popover" ? new WpfSize(380, 1200) : new WpfSize(win.Width, win.Height);
        root.Measure(measureSize);
        var w = target == "popover" ? 380.0 : win.Width;
        var h = target == "popover" ? root.DesiredSize.Height : win.Height;
        root.Arrange(new WpfRect(0, 0, w, h));
        root.UpdateLayout();

        const double scale = 2.0;
        var rtb = new RenderTargetBitmap((int)Math.Ceiling(w * scale), (int)Math.Ceiling(h * scale), 96 * scale, 96 * scale, PixelFormats.Pbgra32);
        var dv = new DrawingVisual();
        using (var dc = dv.RenderOpen())
        {
            // Fill subtle backdrop behind the rounded window shadow
            var backdrop = theme == "dark"
                ? System.Windows.Media.Color.FromRgb(0x0E, 0x10, 0x16)
                : System.Windows.Media.Color.FromRgb(0xEA, 0xED, 0xF3);
            dc.DrawRectangle(new SolidColorBrush(backdrop), null, new WpfRect(0, 0, w, h));
            dc.DrawRectangle(new VisualBrush(root) { Stretch = Stretch.None, AlignmentX = AlignmentX.Left, AlignmentY = AlignmentY.Top }, null, new WpfRect(0, 0, w, h));
        }
        rtb.Render(dv);

        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(outPath)) ?? ".");
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(rtb));
        using (var fs = File.Create(outPath))
        {
            encoder.Save(fs);
        }
        return 0;
    }
}
