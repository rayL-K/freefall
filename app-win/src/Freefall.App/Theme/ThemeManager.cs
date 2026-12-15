using System.Windows;
using System.Windows.Media;
using Microsoft.Win32;
using WpfApp = System.Windows.Application;

namespace Freefall.App.Theme;

public enum AppThemeMode
{
    System,
    Light,
    Dark,
}

public static class ThemeManager
{
    public static bool IsDark { get; private set; }

    public static bool SystemPrefersDark()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
            if (key?.GetValue("AppsUseLightTheme") is int v)
            {
                return v == 0;
            }
        }
        catch { }
        return false;
    }

    public static void Apply(AppThemeMode mode)
    {
        var dark = mode switch
        {
            AppThemeMode.Dark => true,
            AppThemeMode.Light => false,
            _ => SystemPrefersDark(),
        };
        ApplyDark(dark);
    }

    public static void ApplyDark(bool dark)
    {
        IsDark = dark;
        var app = WpfApp.Current;
        if (app is null) return;

        var uri = new Uri(
            dark ? "Theme/DarkTheme.xaml" : "Theme/LightTheme.xaml",
            UriKind.Relative);
        var dict = new ResourceDictionary { Source = uri };

        var merged = app.Resources.MergedDictionaries;
        var existing = merged.FirstOrDefault(d => d.Source?.OriginalString.Contains("Theme.xaml", StringComparison.OrdinalIgnoreCase) == true);
        if (existing is not null)
        {
            merged.Remove(existing);
        }
        merged.Insert(0, dict);
    }

    public static System.Windows.Media.Color Hex(uint hex, byte alpha = 255) =>
        System.Windows.Media.Color.FromArgb(
            alpha,
            (byte)((hex >> 16) & 0xFF),
            (byte)((hex >> 8) & 0xFF),
            (byte)(hex & 0xFF));

    public static System.Windows.Media.Brush ResourceBrush(string key, System.Windows.Media.Color fallback)
    {
        if (WpfApp.Current?.TryFindResource(key) is System.Windows.Media.Brush b)
        {
            return b;
        }
        return new SolidColorBrush(fallback);
    }
}
