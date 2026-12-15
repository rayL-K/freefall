using System.Globalization;
using System.Windows;
using Freefall.Core.Localization;
using WpfApp = System.Windows.Application;

namespace Freefall.App.Services;

public sealed record ComboOption<T>(T Value, string Label)
{
    public override string ToString() => Label;
}

public static class Loc
{
    private const string DictTagKey = "__FreefallLocDict";

    public static AppLanguage Setting { get; private set; } = AppLanguage.System;
    public static ResolvedLanguage Current { get; private set; } = LocalizationCatalog.Resolve(AppLanguage.System);
    public static CultureInfo Culture => LocalizationCatalog.CultureFor(Current);

    public static event Action? LanguageChanged;

    public static string UiFontFamilyName => Current switch
    {
        ResolvedLanguage.ZhHans => "Microsoft YaHei UI, Segoe UI Variable Text, Segoe UI",
        ResolvedLanguage.ZhHant => "Microsoft JhengHei UI, Segoe UI Variable Text, Segoe UI",
        _ => "Segoe UI Variable Text, Segoe UI",
    };

    public static string DisplayFontFamilyName => Current switch
    {
        ResolvedLanguage.ZhHans => "Microsoft YaHei UI, Segoe UI Variable Display, Segoe UI",
        ResolvedLanguage.ZhHant => "Microsoft JhengHei UI, Segoe UI Variable Display, Segoe UI",
        _ => "Segoe UI Variable Display, Segoe UI",
    };

    public static string T(string key) => LocalizationCatalog.Get(Current, key);

    public static string F(string key, params object[] args) => LocalizationCatalog.Format(Current, key, args);

    public static void Apply(AppLanguage setting)
    {
        Setting = setting;
        Current = LocalizationCatalog.Resolve(setting);

        var app = WpfApp.Current;
        if (app is not null)
        {
            var dict = new ResourceDictionary();
            dict[DictTagKey] = true;
            dict["FontUi"] = new System.Windows.Media.FontFamily(UiFontFamilyName);
            dict["FontDisplay"] = new System.Windows.Media.FontFamily(DisplayFontFamilyName);

            foreach (var kvp in LocalizationCatalog.Table(Current))
            {
                dict["Str." + kvp.Key] = kvp.Value;
            }

            var merged = app.Resources.MergedDictionaries;
            var existing = merged.FirstOrDefault(d => d.Contains(DictTagKey));
            if (existing is not null)
            {
                merged.Remove(existing);
            }
            merged.Add(dict);
        }

        LanguageChanged?.Invoke();
    }
}
