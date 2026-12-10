using EXPC.IPBanManager.Core;
using Xunit;
using EXPC.IPBanManager.Infrastructure.Windows;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace EXPC.IPBanManager.Tests;

public class Firewall064Tests
{
    private static readonly DateTimeOffset Now = DateTimeOffset.UtcNow;
    private static string[] Addresses(string prefix, int count) => Enumerable.Range(1, count).Select(i => prefix + i).ToArray();
    private static FirewallRuleEvidence Rule(FirewallCategory category, string[] addresses, int number = 0, bool enabled = true) =>
        new(FirewallRules.Family(category) + number, enabled, "Inbound", category == FirewallCategory.Whitelist ? "Allow" : "Block", true, addresses);
    private static Snapshot State(params FirewallRuleEvidence[] rules) => ContractTests.Healthy with {
        ProcessExists = true, ProcessIdentityValid = true, Whitelist = [], Blacklist = [],
        Firewall = FirewallRules.Observe(rules, true, true, [], Now) };

    [Fact]
    public void DynamicRuleCannotProvePermanentBlacklistCoverage()
    {
        var s = ContractTests.Healthy with { Blacklist = ["203.0.113.40"],
            Firewall = new(true, false, true, [], ["203.0.113.40"], true) };
        Assert.Equal(EnforcementState.Degraded, ProtectionHealth.Enforcement(s).State);
    }

    [Fact] public void Synthetic23Permanent11Trusted21DifferentDynamicIsVerified()
    {
        var black = Addresses("203.0.113.", 23); var white = Addresses("192.0.2.", 11);
        var s = State(Rule(FirewallCategory.PermanentBlacklist, black), Rule(FirewallCategory.Whitelist, white),
            Rule(FirewallCategory.DynamicBlocks, Addresses("198.51.100.", 21))) with { Blacklist = black, Whitelist = white };
        var permanent = BlockCoverage.Compare(s);
        Assert.Equal(23, permanent.ExpectedCount); Assert.Equal(23, permanent.EffectiveCount); Assert.Equal(0, permanent.MissingCount);
        Assert.Equal(11, BlockCoverage.Compare(s, FirewallCategory.Whitelist).EffectiveCount);
        Assert.Equal(0, BlockCoverage.Compare(s, FirewallCategory.Whitelist).MissingCount);
        Assert.Equal(EnforcementState.Enforced, ProtectionHealth.Enforcement(s).State);
        Assert.Empty(ProtectionVerification.Failures(s, true, white));
        Assert.Empty(ProtectionVerification.RecoveryFailures(s, true, white, black));
    }
    [Fact] public void Permanent23Against22ReportsExactMissing()
    {
        var s = State(Rule(FirewallCategory.PermanentBlacklist, Addresses("203.0.113.", 22))) with { Blacklist = Addresses("203.0.113.", 23) };
        Assert.Equal(["203.0.113.23"], BlockCoverage.Compare(s).Missing!);
        Assert.Equal("PERMANENT_BLACKLIST_MISMATCH", ProtectionHealth.Enforcement(s).Reason);
        Assert.Empty(ProtectionVerification.RecoveryFailures(s, true, [], s.Blacklist));
        Assert.Contains("BLACKLIST_FIREWALL", ProtectionVerification.Failures(s, true, []));
    }
    [Fact] public void EmptyPermanentAndAbsentGlobalRuleIsNormal()
    { Assert.Equal(0, BlockCoverage.Compare(State()).MissingCount); Assert.Equal(EnforcementState.Ready, ProtectionHealth.Enforcement(State()).State); }

    [Theory]
    [InlineData(FirewallCategory.Whitelist)][InlineData(FirewallCategory.PermanentBlacklist)][InlineData(FirewallCategory.DynamicBlocks)]
    public void NumberedRulesUnionAndNormalizeDuplicates(FirewallCategory category)
    {
        var s = State(Rule(category, [" 192.0.2.10 ", "2001:db8:0:0:0:0:0:1"]),
            Rule(category, ["192.0.2.10", "2001:DB8::1", "198.51.100.20"], 1));
        s = WithExpected(s, category, ["192.0.2.10", "198.51.100.20", "2001:db8::1"]);
        var delta = BlockCoverage.Compare(s, category);
        Assert.Equal(3, delta.ExpectedCount); Assert.Equal(3, delta.EffectiveCount); Assert.Empty(delta.Missing!); Assert.Empty(delta.Unexpected!);
    }
    [Theory]
    [InlineData(FirewallCategory.Whitelist)][InlineData(FirewallCategory.PermanentBlacklist)][InlineData(FirewallCategory.DynamicBlocks)]
    public void DisabledRulesCannotSupplyEffectiveAddresses(FirewallCategory category)
    {
        var s = WithExpected(State(Rule(category, ["192.0.2.10"], enabled: false)), category, ["192.0.2.10"]);
        var delta = BlockCoverage.Compare(s, category);
        Assert.Equal(0, delta.EffectiveCount); Assert.Equal(["192.0.2.10"], delta.Missing!); Assert.Equal(EnforcementState.Degraded, ProtectionHealth.Enforcement(s).State);
    }
    [Theory]
    [InlineData(FirewallCategory.Whitelist, "direction")][InlineData(FirewallCategory.PermanentBlacklist, "direction")][InlineData(FirewallCategory.DynamicBlocks, "direction")]
    [InlineData(FirewallCategory.Whitelist, "action")][InlineData(FirewallCategory.PermanentBlacklist, "action")][InlineData(FirewallCategory.DynamicBlocks, "action")]
    [InlineData(FirewallCategory.Whitelist, "scope")][InlineData(FirewallCategory.PermanentBlacklist, "scope")][InlineData(FirewallCategory.DynamicBlocks, "scope")]
    public void WrongSemanticsNeverProveProtection(FirewallCategory category, string fault)
    {
        var r = Rule(category, ["192.0.2.10"]);
        r = fault switch { "direction" => r with { Direction = "Outbound" }, "action" => r with { Action = r.Action == "Block" ? "Allow" : "Block" }, _ => r with { ScopeVerified = false } };
        var s = WithExpected(State(r), category, ["192.0.2.10"]);
        // Wrong Action/Direction supplies no addresses; only unknown scope is unverified.
        Assert.Equal(fault == "scope" ? EnforcementState.Unverified : EnforcementState.Degraded, ProtectionHealth.Enforcement(s).State);
        if (fault == "scope") Assert.Null(BlockCoverage.Compare(s, category).Effective);
        else Assert.Equal(["192.0.2.10"], BlockCoverage.Compare(s, category).Missing!);
    }
    [Theory][InlineData("IPBan_Block_backup")][InlineData("Other_IPBan_GlobalBlacklist_0")][InlineData("IPBan_GlobalWhitelist_0_extra")]
    public void UnrelatedNamesNeverClassified(string name) => Assert.Null(FirewallRules.Category(name));

    [Fact] public void Whitelist11Against10HasExactDelta()
    {
        var s = State(Rule(FirewallCategory.Whitelist, Addresses("192.0.2.", 10))) with { Whitelist = Addresses("192.0.2.", 11) };
        Assert.Equal(["192.0.2.11"], BlockCoverage.Compare(s, FirewallCategory.Whitelist).Missing!);
        Assert.Equal("TRUSTED_LIST_MISMATCH", ProtectionHealth.Enforcement(s).Reason);
    }
    [Theory][InlineData("absent", false)][InlineData("enabled", true)][InlineData("disabled", false)][InlineData("wrong-address", false)]
    public void ActiveDynamicBanRequiresItsOwnMatchingEnabledRule(string state, bool pass)
    {
        var rules = new List<FirewallRuleEvidence> { Rule(FirewallCategory.PermanentBlacklist, ["192.0.2.10"]) };
        if (state != "absent") rules.Add(Rule(FirewallCategory.DynamicBlocks, [state == "wrong-address" ? "192.0.2.20" : "192.0.2.10"], enabled: state != "disabled"));
        var s = WithExpected(State(rules.ToArray()), FirewallCategory.DynamicBlocks, ["192.0.2.10"]) with { Blacklist = ["192.0.2.10"] };
        Assert.Empty(BlockCoverage.Compare(s).Missing!);
        Assert.Equal(pass ? EnforcementState.Enforced : EnforcementState.Degraded, ProtectionHealth.Enforcement(s).State);
        Assert.Equal(pass ? 0 : 1, BlockCoverage.Compare(s, FirewallCategory.DynamicBlocks).MissingCount);
    }
    [Fact] public void NoActiveDynamicBansAbsentDynamicRuleDoesNotInvalidatePermanent()
    {
        var s = State(Rule(FirewallCategory.PermanentBlacklist, ["192.0.2.10"])) with { Blacklist = ["192.0.2.10"] };
        Assert.Equal(0, BlockCoverage.Compare(s, FirewallCategory.DynamicBlocks).MissingCount);
        Assert.Equal(EnforcementState.Enforced, ProtectionHealth.Enforcement(s).State);
        Assert.Empty(ProtectionVerification.OperationFailures(s, true, []));
    }
    [Fact] public void SameCountDifferentSetsReportMissingAndUnexpected()
    {
        var s = State(Rule(FirewallCategory.PermanentBlacklist, ["192.0.2.20"])) with { Blacklist = ["192.0.2.10"] };
        var d = BlockCoverage.Compare(s); Assert.Equal(["192.0.2.10"], d.Missing!); Assert.Equal(["192.0.2.20"], d.Unexpected!);
    }
    [Fact] public void StaleDynamicEvidenceDoesNotPollutePermanentDelta()
    {
        var s = WithExpected(State(Rule(FirewallCategory.PermanentBlacklist, ["192.0.2.10"])), FirewallCategory.DynamicBlocks, ["192.0.2.20"]);
        s = s with { Blacklist = ["192.0.2.10"], CurrentBans = s.CurrentBans with { ObservedAt = Now.AddMinutes(-2) } };
        Assert.Empty(BlockCoverage.Compare(s).Missing!); Assert.Null(BlockCoverage.Compare(s, FirewallCategory.DynamicBlocks).Missing);
        Assert.Equal("BAN_EVIDENCE_STALE", ProtectionHealth.Enforcement(s).Reason);
    }
    [Fact] public async Task ActualWindowsQueryWithSyntheticCmdletsIncludesAllFamiliesAndNumberedRules()
    {
        var root = new DirectoryInfo(AppContext.BaseDirectory);
        while (root != null && !File.Exists(Path.Combine(root.FullName, "EXPC-IPBan.sln"))) root = root.Parent;
        string source = File.ReadAllText(Path.Combine(root!.FullName, "src", "EXPC.IPBanManager.Infrastructure.Windows", "WindowsProbe.cs"));
        var match = Regex.Match(source, "PowerShellAsync\\(\"\"\"(?<query>.*?)\"\"\"\\)", RegexOptions.Singleline);
        Assert.True(match.Success);
        // Every NetSecurity cmdlet used by the production query is shadowed. No live reads/writes.
        const string fixtures = """
            function Get-NetFirewallRule { param($PolicyStore)
              foreach($spec in @(@('IPBan_GlobalWhitelist_0','Allow','192.0.2.10'),@('IPBan_GlobalBlacklist_0','Block','203.0.113.10'),@('IPBan_GlobalBlacklist_1','Block','203.0.113.20'),@('IPBan_Block_0','Block','198.51.100.10'))) {
                [pscustomobject]@{Name=$spec[0];DisplayName=$spec[0];Enabled='True';Direction='Inbound';Action=$spec[1];Profile='Any';RemoteAddress=$spec[2]}
              }
            }
            function Get-NetFirewallAddressFilter { param([Parameter(ValueFromPipeline=$true)]$InputObject) process { [pscustomobject]@{RemoteAddress=@($InputObject.RemoteAddress);LocalAddress='Any'} } }
            function Get-NetFirewallPortFilter { param([Parameter(ValueFromPipeline=$true)]$InputObject) process { [pscustomobject]@{Protocol='Any';LocalPort='Any';RemotePort='Any'} } }
            function Get-NetFirewallApplicationFilter { param([Parameter(ValueFromPipeline=$true)]$InputObject) process { [pscustomobject]@{Program='Any'} } }
            function Get-NetFirewallServiceFilter { param([Parameter(ValueFromPipeline=$true)]$InputObject) process { [pscustomobject]@{Service='Any'} } }
            function Get-NetFirewallInterfaceFilter { param([Parameter(ValueFromPipeline=$true)]$InputObject) process { [pscustomobject]@{InterfaceAlias='Any'} } }
            function Get-NetFirewallInterfaceTypeFilter { param([Parameter(ValueFromPipeline=$true)]$InputObject) process { [pscustomobject]@{InterfaceType='Any'} } }
            function Get-NetFirewallProfile { param($PolicyStore) [pscustomobject]@{Enabled=$true} }
            """;
        string json = await new ProcessRunner().PowerShellAsync(fixtures + "\n" + match.Groups["query"].Value);
        using var doc = JsonDocument.Parse(json); var data = doc.RootElement;
        var rules = JsonSerializer.Deserialize<FirewallRuleEvidence[]>(data.GetProperty("Rules").GetRawText())!;
        var f = FirewallRules.Observe(rules, data.GetProperty("Enabled").GetBoolean(), data.GetProperty("ScopeVerified").GetBoolean(), [], Now);
        Assert.Equal(4, rules.Length); Assert.True(f.ScopeVerified); Assert.True(f.Enabled);
        Assert.Equal(["192.0.2.10"], f.Whitelist); Assert.Equal(["203.0.113.10", "203.0.113.20"], f.PermanentBlocked);
        Assert.Equal(["198.51.100.10"], f.Blocked);
    }
    private static Snapshot WithExpected(Snapshot s, FirewallCategory category, string[] expected) => category switch {
        FirewallCategory.Whitelist => s with { Whitelist = expected },
        FirewallCategory.PermanentBlacklist => s with { Blacklist = expected },
        _ => s with { CurrentBans = new() { ObservedAt = Now, Available = true,
            Decisions = expected.Select(ip => new TemporaryBan(ip, Now.AddMinutes(-1), Now.AddHours(1))).ToArray() } } };
}
