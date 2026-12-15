using System.Globalization;
using System.Text.RegularExpressions;
using Freefall.Core;
using Freefall.Core.Localization;
using Xunit;

namespace Freefall.Core.Tests;

public partial class LocalizationTests
{
    [GeneratedRegex(@"\{(\d+)(?:[^}]*)\}")]
    private static partial Regex PlaceholderRegex();

    [Theory]
    [InlineData("zh-CN", ResolvedLanguage.ZhHans)]
    [InlineData("zh-SG", ResolvedLanguage.ZhHans)]
    [InlineData("zh-Hans", ResolvedLanguage.ZhHans)]
    [InlineData("zh-Hans-CN", ResolvedLanguage.ZhHans)]
    [InlineData("zh-CHS", ResolvedLanguage.ZhHans)]
    [InlineData("zh-TW", ResolvedLanguage.ZhHant)]
    [InlineData("zh-HK", ResolvedLanguage.ZhHant)]
    [InlineData("zh-MO", ResolvedLanguage.ZhHant)]
    [InlineData("zh-Hant", ResolvedLanguage.ZhHant)]
    [InlineData("zh-Hant-TW", ResolvedLanguage.ZhHant)]
    [InlineData("zh-CHT", ResolvedLanguage.ZhHant)]
    [InlineData("en-US", ResolvedLanguage.En)]
    [InlineData("ja-JP", ResolvedLanguage.En)]
    public void SystemLanguageDetection_MatchesRegionalVariant(string cultureName, ResolvedLanguage expected)
    {
        var culture = CultureInfo.GetCultureInfo(cultureName);
        Assert.Equal(expected, LocalizationCatalog.Resolve(AppLanguage.System, culture));
    }

    [Fact]
    public void ExplicitLanguageOverrides_BypassSystemCulture()
    {
        var tw = CultureInfo.GetCultureInfo("zh-TW");
        var cn = CultureInfo.GetCultureInfo("zh-CN");
        var us = CultureInfo.GetCultureInfo("en-US");

        Assert.Equal(ResolvedLanguage.ZhHans, LocalizationCatalog.Resolve(AppLanguage.ZhHans, tw));
        Assert.Equal(ResolvedLanguage.ZhHant, LocalizationCatalog.Resolve(AppLanguage.ZhHant, cn));
        Assert.Equal(ResolvedLanguage.En, LocalizationCatalog.Resolve(AppLanguage.En, cn));
        Assert.Equal(ResolvedLanguage.ZhHant, LocalizationCatalog.Resolve(AppLanguage.ZhHant, us));
    }

    [Theory]
    [InlineData(null, AppLanguage.System, "system")]
    [InlineData("system", AppLanguage.System, "system")]
    [InlineData("zh-CN", AppLanguage.ZhHans, "zh-CN")]
    [InlineData("zh_hans", AppLanguage.ZhHans, "zh-CN")]
    [InlineData("zh-TW", AppLanguage.ZhHant, "zh-TW")]
    [InlineData("zh-Hant", AppLanguage.ZhHant, "zh-TW")]
    [InlineData("zh-HK", AppLanguage.ZhHant, "zh-TW")]
    [InlineData("en", AppLanguage.En, "en")]
    public void ParseAndSerializeSetting_RoundTrips(string? raw, AppLanguage expectedEnum, string expectedWire)
    {
        var parsed = LocalizationCatalog.ParseSetting(raw);
        Assert.Equal(expectedEnum, parsed);
        Assert.Equal(expectedWire, LocalizationCatalog.ToSettingString(parsed));
    }

    [Fact]
    public void AllLanguageTables_HaveIdenticalKeysNonEmptyValuesAndMatchingPlaceholders()
    {
        var en = StringsEn.All;
        var hans = StringsZhHans.All;
        var hant = StringsZhHant.All;

        var missingInHans = en.Keys.Except(hans.Keys).ToList();
        var extraInHans = hans.Keys.Except(en.Keys).ToList();
        var missingInHant = en.Keys.Except(hant.Keys).ToList();
        var extraInHant = hant.Keys.Except(en.Keys).ToList();

        Assert.Empty(missingInHans);
        Assert.Empty(extraInHans);
        Assert.Empty(missingInHant);
        Assert.Empty(extraInHant);

        foreach (var key in en.Keys)
        {
            Assert.False(string.IsNullOrWhiteSpace(en[key]), $"StringsEn.{key} is empty");
            Assert.False(string.IsNullOrWhiteSpace(hans[key]), $"StringsZhHans.{key} is empty");
            Assert.False(string.IsNullOrWhiteSpace(hant[key]), $"StringsZhHant.{key} is empty");

            var pEn = PlaceholderRegex().Matches(en[key]).Select(m => m.Groups[1].Value).Distinct().OrderBy(x => x).ToList();
            var pHans = PlaceholderRegex().Matches(hans[key]).Select(m => m.Groups[1].Value).Distinct().OrderBy(x => x).ToList();
            var pHant = PlaceholderRegex().Matches(hant[key]).Select(m => m.Groups[1].Value).Distinct().OrderBy(x => x).ToList();

            Assert.Equal(pEn, pHans);
            Assert.Equal(pEn, pHant);
        }
    }

    [Fact]
    public void BrainLaunch_ExplainLogTail_ReturnsLocalizedMessages()
    {
        const string portErr = "OSError: [WinError 10048] Only one usage of each socket address";
        Assert.Contains("Port 8765", BrainLaunch.ExplainLogTail(portErr, 8765, ResolvedLanguage.En));
        Assert.Contains("8765", BrainLaunch.ExplainLogTail(portErr, 8765, ResolvedLanguage.ZhHans));
        Assert.Contains("端口", BrainLaunch.ExplainLogTail(portErr, 8765, ResolvedLanguage.ZhHans));
        Assert.Contains("連接埠", BrainLaunch.ExplainLogTail(portErr, 8765, ResolvedLanguage.ZhHant));

        Assert.Equal("本地", LocalizationCatalog.ProviderDisplayName(ResolvedLanguage.ZhHans, "Local"));
        Assert.Equal("本機", LocalizationCatalog.ProviderDisplayName(ResolvedLanguage.ZhHant, "Local"));
        Assert.Equal("演示模式", LocalizationCatalog.ProviderDisplayName(ResolvedLanguage.ZhHans, "Demo"));
        Assert.Equal("示範模式", LocalizationCatalog.ProviderDisplayName(ResolvedLanguage.ZhHant, "Demo"));
    }
}
