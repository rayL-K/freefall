using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;
using Freefall.App.Theme;
using Freefall.Client;
using Freefall.Core;
using Freefall.Core.Localization;

namespace Freefall.App.Services;

public sealed class AppSettingsData
{
    [JsonPropertyName("mode")]
    public string Mode { get; set; } = "background";

    [JsonPropertyName("brain_url")]
    public string BrainUrl { get; set; } = FreefallConstants.DefaultBrainUrl;

    [JsonPropertyName("provider")]
    public string Provider { get; set; } = "OpenAI";

    [JsonPropertyName("model")]
    public string Model { get; set; } = "gpt-6-luna";

    [JsonPropertyName("drive_consent")]
    public bool DriveConsent { get; set; }

    [JsonPropertyName("confirm_risky")]
    public bool ConfirmRisky { get; set; } = true;

    [JsonPropertyName("countdown")]
    public int Countdown { get; set; } = 3;

    [JsonPropertyName("show_buddy")]
    public bool ShowBuddy { get; set; } = true;

    [JsonPropertyName("follow_cursor")]
    public bool FollowCursor { get; set; } = false;

    [JsonPropertyName("speed")]
    public double Speed { get; set; } = 0.5;

    [JsonPropertyName("see_freefall")]
    public bool LetModelSeeFreefall { get; set; }

    [JsonPropertyName("onboarded")]
    public bool Onboarded { get; set; }

    [JsonPropertyName("live_provider")]
    public string LiveProvider { get; set; } = LiveProviders.AppDefault;

    [JsonPropertyName("auto_start_brain")]
    public bool AutoStartBrain { get; set; } = true;

    [JsonPropertyName("talk_hotkey")]
    public string TalkHotkey { get; set; } = "CtrlSpace";

    [JsonPropertyName("theme_mode")]
    public string ThemeMode { get; set; } = "System";

    [JsonPropertyName("language")]
    public string Language { get; set; } = "system";
}

public static class SettingsStore
{
    private static readonly JsonSerializerOptions JsonOpts = new() { WriteIndented = true };

    public static string SettingsPath => Path.Combine(BrainProcess.AppDataDirectory, "settings.json");

    public static AppSettingsData Load()
    {
        try
        {
            if (!File.Exists(SettingsPath)) return new AppSettingsData();
            var json = File.ReadAllText(SettingsPath);
            return JsonSerializer.Deserialize<AppSettingsData>(json, JsonOpts) ?? new AppSettingsData();
        }
        catch
        {
            return new AppSettingsData();
        }
    }

    public static void Save(AppSettingsData data)
    {
        try
        {
            var tmp = SettingsPath + ".tmp";
            File.WriteAllText(tmp, JsonSerializer.Serialize(data, JsonOpts));
            File.Move(tmp, SettingsPath, overwrite: true);
        }
        catch { }
    }

    public static AppThemeMode ParseTheme(string? s) => s switch
    {
        "Light" => AppThemeMode.Light,
        "Dark" => AppThemeMode.Dark,
        _ => AppThemeMode.System,
    };

    public static AppLanguage ParseLanguage(string? s) => LocalizationCatalog.ParseSetting(s);
}
