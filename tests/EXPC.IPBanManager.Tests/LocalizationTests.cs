using EXPC.IPBanManager.App;
using Xunit;

namespace EXPC.IPBanManager.Tests;

[CollectionDefinition("Language", DisableParallelization = true)]
public sealed class LanguageCollection { }

[Collection("Language")]
public sealed class LocalizationTests
{
    [Fact] public void ConfirmedUxAndVerifyMessagesHaveRuEnResources()
    {
        try
        {
            foreach (string language in new[] { "ru", "en" })
            {
                L.SetLanguage(language);
                foreach (string key in new[] { "TrustedLoad", "TrustedSave", "TrustedInvalidInLog", "TrustedNotApplied", "ProtectionVerifyFailed", "verify.BLOCK_DISABLED" })
                    Assert.False(string.IsNullOrWhiteSpace(L.Get(key)));
                Assert.DoesNotContain("PROTECTION_VERIFY_FAILED", L.Message("PROTECTION_VERIFY_FAILED[BLOCK_DISABLED,SERVICE]"));
            }
        }
        finally { L.SetLanguage("ru"); }
    }
    [Fact]
    public void BothLanguagesHaveEveryResourceAndSwitchWithoutRestart()
    {
        try
        {
            foreach (var language in new[] { "ru", "en" })
            {
                L.SetLanguage(language);
                foreach (string key in L.Keys) Assert.False(string.IsNullOrWhiteSpace(L.Get(key)), key);
            }
            Assert.Equal("Home", L.Get("nav.home"));
            L.SetLanguage("ru"); Assert.Equal("Главная", L.Get("nav.home"));
            Assert.Equal("✓ АКТИВНО", L.Display("✓ ACTIVE"));
            Assert.Equal("192.0.2.10", L.Display("192.0.2.10"));
            Assert.Equal(@"C:\Program Files\IPBan", L.Display(@"C:\Program Files\IPBan"));
        }
        finally { L.SetLanguage("ru"); }
    }
    [Fact]
    public void UnsupportedLanguageUsesEnglishFallback()
    {
        try { L.SetLanguage("de"); Assert.Equal("en", L.Language); }
        finally { L.SetLanguage("ru"); }
    }
    [Fact]
    public void ApplicationMessagesTranslateWithoutChangingTechnicalArgumentsOrNativeRaw()
    {
        try
        {
            L.SetLanguage("ru");
            Assert.Equal("Версия приложения: 0.5.0", L.Message("Application version: 0.5.0"));
            Assert.Equal("Диагностика: C:\\Program Files\\IPBan", L.Message("Diagnostics: C:\\Program Files\\IPBan"));
            Assert.Equal("Применение private trusted list: 3 записей; существующий Whitelist сохраняется.", L.Message("Apply private trusted list: 3 entries; existing operational Whitelist will be preserved."));
            const string raw = "2026-10-04 12:30:00|WARN|Service starting 192.0.2.10\r\n";
            var entry = LogPresentation.Parse(raw, LogSource.Native).Single();
            Assert.Equal(raw, entry.Raw + entry.LineEnding);
            Assert.Equal(entry.Message, entry.DisplayMessage);
            L.SetLanguage("en");
            Assert.Equal("IPBan stopped. Automatic blocking disabled.", L.Message("IPBan остановлен. Автоматическая блокировка отключена."));
            Assert.Equal("Installation verified: HEALTHY, Stopped. Next: enable 6-24-30.", L.Message("Установка проверена: HEALTHY, Stopped. Следующий шаг — Включить 6-24-30."));
            Assert.Equal("Config saved; backup: C:\\Приватная папка\\192.0.2.10", L.Message("Config сохранён; backup: C:\\Приватная папка\\192.0.2.10"));
        }
        finally { L.SetLanguage("ru"); }
    }
    [Fact]
    public void PreferencesPersistOnlyLanguageAndMotion()
    {
        string dir = Path.Combine(Path.GetTempPath(), "EXPC-Preferences-" + Guid.NewGuid().ToString("N"));
        string path = Path.Combine(dir, "settings.local.json");
        try
        {
            var expected = new UserPreferences("en", true); expected.Save(path);
            Assert.Equal(expected, UserPreferences.Load(path));
            Assert.DoesNotContain("IPAddress", File.ReadAllText(path));
            Assert.Empty(Directory.GetFiles(dir, "*.tmp"));
        }
        finally { File.Delete(path); Directory.Delete(dir); }
    }
    [Theory]
    [InlineData("Windows 10 Pro", "Professional", "25H2", "26200", "100", "Windows 11 Pro • 25H2 • Build 26200.100")]
    [InlineData("Windows 10 Pro", "Professional", "22H2", "19045", "10", "Windows 10 Pro • 22H2 • Build 19045.10")]
    [InlineData("Windows Server 2025", "ServerStandard", "24H2", "26100", "1", "Windows Server 2025 • 24H2 • Build 26100.1")]
    public void WindowsNameUsesActualBuildAndPreservesServer(string product, string edition, string display, string build, string revision, string expected)
        => Assert.Equal(expected, WindowsDisplay.Format(product, edition, display, build, revision));
}
