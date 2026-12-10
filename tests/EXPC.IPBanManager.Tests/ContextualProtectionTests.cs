using EXPC.IPBanManager.Core;
using EXPC.IPBanManager.Infrastructure.Windows;
using EXPC.IPBanManager.App;
using Xunit;

namespace EXPC.IPBanManager.Tests;

[Collection("Language")]
public class ContextualProtectionTests
{
    private static Snapshot Ready => ContractTests.Healthy with { ProcessExists = true, ProcessIdentityValid = true,
        Firewall = new(true, false, false, [], [], true), Whitelist = [], Blacklist = [] };
    private static string Line(DateTimeOffset at, string text) => at.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss") + " | " + text + " 203.0.113.40";
    private static CurrentBanState Ban(DateTimeOffset now) => CurrentBanParser.Read([Line(now.AddMinutes(-2), "Banning ip address duration 24:00:00")], now);

    [Theory][InlineData("ru")][InlineData("en")]
    public void ExactPairedNavigationIsPreserved(string language)
    {
        string[] expected = language == "ru" ? ["Главная", "Установка", "Проверка / Защита 6-24-30", "Белые списки", "Блокировки", "Обновление / Восстановление", "Служба IPBan / Настройки"] :
            ["Home", "Install", "Check / 6-24-30 Protection", "Trusted Lists", "Blocks", "Update / Recovery", "IPBan Service / Settings"];
        try { L.SetLanguage(language); Assert.Equal(expected, PageMap.Pages.Select(p => L.Get("nav." + p))); }
        finally { L.SetLanguage("ru"); }
    }

    [Theory][InlineData(true)][InlineData(false)]
    public void NoBansAndNoRuleOperationPassesWhileOverallReady(bool policy)
    {
        Assert.Empty(ProtectionVerification.OperationFailures(Ready, policy, []));
        Assert.Empty(ProtectionVerification.Failures(Ready, policy, []));
        Assert.Equal("READY", Ready.Overall); Assert.Equal("NO_CURRENT_BLOCKS", ProtectionHealth.Enforcement(Ready).Reason);
    }
    [Theory][InlineData("enabled")][InlineData("missing")][InlineData("disabled")][InlineData("wrong-address")]
    public void IndependentCurrentBanRequiresEffectiveAddressCoverage(string rule)
    {
        var now = DateTimeOffset.Now;
        var s = Ready with { CurrentBans = Ban(now), Firewall = Ready.Firewall with {
            BlockRule = rule is "enabled" or "wrong-address", BlockRuleDisabled = rule == "disabled",
            Blocked = rule == "enabled" ? ["203.0.113.40"] : rule == "wrong-address" ? ["192.0.2.10"] : [] } };
        Assert.Equal(rule == "enabled" ? "PROTECTED" : "ATTENTION", s.Overall);
        Assert.Equal(rule == "enabled", ProtectionVerification.Failures(s, true, []).Length == 0);
        // These operations committed valid configuration: global enforcement cannot rewrite their result.
        Assert.Empty(ProtectionVerification.OperationFailures(s, true, []));
        Assert.Empty(ProtectionVerification.OperationFailures(s, false, []));
    }
    [Theory][InlineData("24:00:00", 24)][InlineData("1.00:00:00", 24)][InlineData("01:00:00:00", 24)][InlineData("00:30:00", 0.5)]
    public void ExplicitNativeDurationsAreUnderstood(string value, double hours)
    { Assert.True(CurrentBanParser.TryDuration(value, out var duration)); Assert.Equal(TimeSpan.FromHours(hours), duration); }
    [Theory][InlineData(25, false)][InlineData(23, true)][InlineData(24, false)]
    public void HistoricalBanExpiresWithoutDependingOnFirewall(double ageHours, bool active)
    {
        var now = DateTimeOffset.Now;
        var state = CurrentBanParser.Read([Line(now.AddHours(-ageHours), "Banning ip address duration 24:00:00")], now);
        Assert.Equal(active, state.Active(now).Length > 0);
        Assert.Equal(active ? "ATTENTION" : "READY", (Ready with { CurrentBans = state }).Overall);
    }
    [Fact] public void ConfirmedUnbanRemovesExpectedBanButRequestDoesNot()
    {
        var now = DateTimeOffset.Now;
        string ban = Line(now.AddMinutes(-2), "Banning ip address duration 24:00:00");
        Assert.Single(CurrentBanParser.Read([ban, Line(now.AddMinutes(-1), "Unban requested")], now).Active(now));
        Assert.Empty(CurrentBanParser.Read([ban, Line(now.AddMinutes(-1), "Unbanning ip address")], now).Active(now));
    }
    [Theory][InlineData("Banning ip address")][InlineData("Banning ip address duration unknown")]
    [InlineData("Banning ip address duration 99:99:99")][InlineData("Preparing ip address duration 24:00:00")]
    public void MissingOrInvalidExpiryNeverCreatesCurrentBan(string text)
    { var now = DateTimeOffset.Now; Assert.Empty(CurrentBanParser.Read([Line(now.AddMinutes(-1), text)], now).Active(now)); }
    [Fact] public void StaleKnownBanNeverTurnsIntoReady()
    {
        var now = DateTimeOffset.Now;
        Assert.Equal("BAN_EVIDENCE_STALE", ProtectionHealth.Enforcement(Ready with { CurrentBans = Ban(now.AddMinutes(-2)) }, now).Reason);
    }
    [Fact] public void RotationDoesNotEraseKnownUnexpiredBanAndUnbanStillClearsIt()
    {
        var now = DateTimeOffset.Now; var previous = Ban(now);
        Assert.Single(CurrentBanParser.Read([], now.AddSeconds(30), previous).Active(now));
        Assert.Empty(CurrentBanParser.Read([Line(now, "Unbanning ip address")], now.AddSeconds(30), previous).Active(now));
        Assert.Equal("UNBANNED", BanParser.Parse(Line(now, "Unbanning ip address"))!.Action);
    }
    [Fact] public void ExplicitTimezoneAndFractionalDurationAreNotMisinterpreted()
    {
        var at = new DateTimeOffset(2026, 10, 5, 12, 0, 0, TimeSpan.Zero);
        var state = CurrentBanParser.Read(["2026-10-05T12:00:00+00:00 | Banning ip address 203.0.113.40 duration 00:00:05.000"], at);
        Assert.Single(state.Active(at.AddSeconds(4))); Assert.Empty(state.Active(at.AddSeconds(5)));
    }
    [Theory][InlineData(true)][InlineData(false)]
    public async Task ActualConfigTransactionWithAbsentBlockRulePasses(bool policy)
    {
        var root = new DirectoryInfo(AppContext.BaseDirectory);
        while (root != null && !File.Exists(Path.Combine(root.FullName, "EXPC-IPBan.sln"))) root = root.Parent;
        string folder = Path.Combine(root!.FullName, "artifacts", "test-fixtures", "contextual-" + Guid.NewGuid().ToString("N"));
        string install = Path.Combine(folder, "install"), data = Path.Combine(folder, "data"); Directory.CreateDirectory(install);
        string path = Path.Combine(install, "ipban.config");
        File.WriteAllText(path, "<configuration><appSettings><add key='Whitelist' value='192.0.2.10'/></appSettings></configuration>");
        bool running = true; var steps = new List<string>();
        Snapshot Read()
        {
            var config = WindowsProbe.ReadEffectiveConfig(install);
            return Ready with { PolicyValid = config.HasPolicy, Whitelist = config.Entries("Whitelist"),
                Service = Ready.Service with { State = running ? "Running" : "Stopped" }, ProcessExists = running, ProcessIdentityValid = running };
        }
        var workflow = new ProfileApplication(() => Task.FromResult(Read()),
            () => { running = false; steps.Add("stop"); return Task.CompletedTask; },
            () => { running = true; steps.Add("start"); return Task.CompletedTask; },
            expected => { steps.Add("verify"); var failures = ProtectionVerification.OperationFailures(Read(), policy, expected);
                return Task.FromResult(new OperationResult(failures.Length == 0, string.Join(',', failures))); }, (_, _) => { }, install, data);
        var result = policy ? await workflow.RunAsync() : await workflow.RunWhitelistAsync(["198.51.100.20"]);
        Assert.True(result.Success, result.Message); Assert.Equal(["stop", "start", "verify"], steps);
        Assert.Contains("192.0.2.10", Read().Whitelist);
        if (policy) Assert.True(Read().PolicyValid); else Assert.Contains("198.51.100.20", Read().Whitelist);
        Assert.False(Read().Firewall.BlockRule);
    }

    [Theory][InlineData("config", "PROFILE")][InlineData("policy", "PROFILE")]
    [InlineData("service", "SERVICE")][InlineData("process", "PROCESS_IDENTITY")]
    [InlineData("identity", "PROCESS_IDENTITY")][InlineData("firewall", "FIREWALL_READ")]
    [InlineData("trusted", "TRUSTED_CONFIG")]
    public void OperationPostconditionsAreStillStrict(string fault, string expected)
    {
        var s = fault switch {
            "config" => Ready with { ConfigValid = false }, "policy" => Ready with { PolicyValid = false },
            "service" => Ready with { Service = Ready.Service with { State = "Stopped" } },
            "process" => Ready with { ProcessExists = false }, "identity" => Ready with { ProcessIdentityValid = false },
            "firewall" => Ready with { Firewall = Ready.Firewall with { Readable = false } }, _ => Ready };
        Assert.Contains(expected, ProtectionVerification.OperationFailures(s, true, fault == "trusted" ? ["192.0.2.10"] : []));
    }
    [Fact] public void WhitelistOperationDoesNotPretendToVerifyFirewallHealth()
    {
        var s = Ready with { Firewall = Ready.Firewall with { Readable = false } };
        Assert.Empty(ProtectionVerification.OperationFailures(s, false, []));
        Assert.Equal("ATTENTION", s.Overall);
    }
    [Fact] public void ReplayedOlderDecisionCannotShortenKnownCurrentBan()
    {
        var now = DateTimeOffset.Now;
        var state = CurrentBanParser.Read([Line(now.AddHours(-25), "Banning ip address duration 24:00:00")], now, Ban(now));
        Assert.Single(state.Active(now));
    }
}
