using System.Globalization;

namespace Freefall.Core.Localization;

public static class LocalizationCatalog
{
    public static AppLanguage ParseSetting(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return AppLanguage.System;
        var norm = value.Trim().ToLowerInvariant().Replace('_', '-');
        return norm switch
        {
            "zh-cn" or "zh-sg" or "zh-hans" or "zhhans" or "zh-chs" => AppLanguage.ZhHans,
            "zh-tw" or "zh-hk" or "zh-mo" or "zh-hant" or "zhhant" or "zh-cht" => AppLanguage.ZhHant,
            "en" or "en-us" or "en-gb" => AppLanguage.En,
            _ => AppLanguage.System,
        };
    }

    public static string ToSettingString(AppLanguage lang) => lang switch
    {
        AppLanguage.ZhHans => "zh-CN",
        AppLanguage.ZhHant => "zh-TW",
        AppLanguage.En => "en",
        _ => "system",
    };

    public static ResolvedLanguage Resolve(AppLanguage setting, CultureInfo? uiCulture = null) => setting switch
    {
        AppLanguage.ZhHans => ResolvedLanguage.ZhHans,
        AppLanguage.ZhHant => ResolvedLanguage.ZhHant,
        AppLanguage.En => ResolvedLanguage.En,
        _ => ResolveFromCulture(uiCulture ?? CultureInfo.CurrentUICulture),
    };

    public static ResolvedLanguage ResolveFromCulture(CultureInfo culture)
    {
        var name = culture.Name;
        if (string.IsNullOrEmpty(name)) return ResolvedLanguage.En;

        if (!name.StartsWith("zh", StringComparison.OrdinalIgnoreCase))
        {
            return ResolvedLanguage.En;
        }

        if (name.Contains("Hant", StringComparison.OrdinalIgnoreCase)
            || name.EndsWith("-TW", StringComparison.OrdinalIgnoreCase)
            || name.EndsWith("-HK", StringComparison.OrdinalIgnoreCase)
            || name.EndsWith("-MO", StringComparison.OrdinalIgnoreCase)
            || name.Equals("zh-CHT", StringComparison.OrdinalIgnoreCase))
        {
            return ResolvedLanguage.ZhHant;
        }

        return ResolvedLanguage.ZhHans;
    }

    public static CultureInfo CultureFor(ResolvedLanguage lang) => lang switch
    {
        ResolvedLanguage.ZhHans => CultureInfo.GetCultureInfo("zh-CN"),
        ResolvedLanguage.ZhHant => CultureInfo.GetCultureInfo("zh-TW"),
        _ => CultureInfo.GetCultureInfo("en-US"),
    };

    public static IReadOnlyDictionary<string, string> Table(ResolvedLanguage lang) => lang switch
    {
        ResolvedLanguage.ZhHans => StringsZhHans.All,
        ResolvedLanguage.ZhHant => StringsZhHant.All,
        _ => StringsEn.All,
    };

    public static string Get(ResolvedLanguage lang, string key)
    {
        var table = Table(lang);
        if (table.TryGetValue(key, out var val)) return val;
        if (StringsEn.All.TryGetValue(key, out var fallback)) return fallback;
        return key;
    }

    public static string Format(ResolvedLanguage lang, string key, params object[] args) =>
        string.Format(CultureFor(lang), Get(lang, key), args);

    public static string ModeTitle(ResolvedLanguage lang, InputMode mode) => mode switch
    {
        InputMode.DryRun => Get(lang, "Mode.DryRun"),
        InputMode.Background => Get(lang, "Mode.Background"),
        InputMode.Drive => Get(lang, "Mode.Drive"),
        _ => Get(lang, "Mode.DryRun"),
    };

    public static string ModeNote(ResolvedLanguage lang, InputMode mode) => mode switch
    {
        InputMode.DryRun => Get(lang, "Mode.Note.DryRun"),
        InputMode.Background => Get(lang, "Mode.Note.Background"),
        InputMode.Drive => Get(lang, "Mode.Note.Drive"),
        _ => Get(lang, "Mode.Note.DryRun"),
    };

    public static string ProviderDisplayName(ResolvedLanguage lang, string providerName) => providerName switch
    {
        "Local" => Get(lang, "Provider.Local"),
        "Demo" => Get(lang, "Provider.Demo"),
        _ => providerName,
    };

    public static string ProviderKeyHint(ResolvedLanguage lang, string vendor) => vendor switch
    {
        "openrouter" => Get(lang, "Provider.Hint.openrouter"),
        "openai" => Get(lang, "Provider.Hint.openai"),
        "anthropic" => Get(lang, "Provider.Hint.anthropic"),
        "gemini" => Get(lang, "Provider.Hint.gemini"),
        "ollama" => Get(lang, "Provider.Hint.ollama"),
        "fake" => Get(lang, "Provider.Hint.fake"),
        _ => "",
    };
}
