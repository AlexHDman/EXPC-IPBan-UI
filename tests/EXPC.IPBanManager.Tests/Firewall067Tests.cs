using EXPC.IPBanManager.Core;
using EXPC.IPBanManager.App;
using Xunit;

namespace EXPC.IPBanManager.Tests;

public class Firewall067Tests
{
    private static readonly DateTimeOffset Now = DateTimeOffset.UtcNow;
    private static string[] Addresses(string prefix, int count) => Enumerable.Range(1, count).Select(i => prefix + i).ToArray();
    private static FirewallRuleEvidence Rule(FirewallCategory category, string[] addresses, int number = 0) =>
        new(FirewallRules.Family(category) + number, true, "Inbound", category == FirewallCategory.Whitelist ? "Allow" : "Block", true, addresses);
    private static Snapshot State(params FirewallRuleEvidence[] rules) => ContractTests.Healthy with {
        ProcessExists = true, ProcessIdentityValid = true, Whitelist = [], Blacklist = [],
        CurrentBans = new() { Available = true, ObservedAt = Now },
        Firewall = FirewallRules.Observe(rules, true, true, [], Now) };

    [Fact] public void SyntheticElevenTrustedTwentyThreePermanentSeparateDynamicHasNoFalseWarning()
    {
        var white = Addresses("192.0.2.", 11); var black = Addresses("203.0.113.", 23); var dynamic = Addresses("198.51.100.", 21);
        var s = State(Rule(FirewallCategory.Whitelist, white), Rule(FirewallCategory.PermanentBlacklist, black),
            Rule(FirewallCategory.DynamicBlocks, dynamic)) with { Whitelist = white, Blacklist = black,
            CurrentBans = new() { Available = true, ObservedAt = Now, Decisions = dynamic.Select(ip => new TemporaryBan(ip, Now.AddMinutes(-1), Now.AddHours(1))).ToArray() } };
        foreach (var d in BlockCoverage.All(s, Now)) { Assert.Empty(d.Missing!); Assert.True(BlockDifferencePresentation.IsConsistent(d)); }
        Assert.Equal("PROTECTED", ProtectionHealth.Overall(s, Now)); Assert.Empty(ProtectionHealth.Issues(s, Now));
        Assert.Empty(ProtectionVerification.RecoveryFailures(s, true, white, black));
    }
    [Fact] public void TwentyFiveRawPermanentEntriesUnionToTwentyThreeUniqueWithCrossFamilyOverlap()
    {
        var black = Addresses("203.0.113.", 23);
        var s = State(Rule(FirewallCategory.PermanentBlacklist, black.Take(12).ToArray()),
            Rule(FirewallCategory.PermanentBlacklist, black.Skip(10).Reverse().ToArray(), 1),
            Rule(FirewallCategory.DynamicBlocks, [black[0]])) with { Blacklist = black.Reverse().ToArray() };
        var d = BlockCoverage.Compare(s, Now); Assert.Equal(23, d.ExpectedCount); Assert.Equal(23, d.EffectiveCount); Assert.Equal(0, d.MissingCount);
    }
    [Theory][InlineData(FirewallCategory.Whitelist)][InlineData(FirewallCategory.PermanentBlacklist)][InlineData(FirewallCategory.DynamicBlocks)]
    public void OtherFamiliesCannotSupplyMissingExpectedAddress(FirewallCategory category)
    {
        var ip = "192.0.2.10";
        var s = State(Enum.GetValues<FirewallCategory>().Where(c => c != category).Select(c => Rule(c, [ip])).ToArray());
        s = category switch { FirewallCategory.Whitelist => s with { Whitelist = [ip] },
            FirewallCategory.PermanentBlacklist => s with { Blacklist = [ip] },
            _ => s with { CurrentBans = new() { Available = true, ObservedAt = Now, Decisions = [new(ip, Now.AddMinutes(-1), Now.AddHours(1))] } } };
        Assert.Equal([ip], BlockCoverage.Compare(s, category, Now).Missing!); Assert.Equal("ATTENTION", ProtectionHealth.Overall(s, Now));
    }
    [Theory][InlineData("203.0.113.0/24")][InlineData("203.0.113.1-203.0.113.254")]
    public void EffectiveRangeCoversIndividualPermanentAddressesWithoutFalseMissing(string range)
    {
        var s = State(Rule(FirewallCategory.PermanentBlacklist, [range])) with { Blacklist = Addresses("203.0.113.", 23) };
        Assert.Equal("PROTECTED", ProtectionHealth.Overall(s, Now)); Assert.Empty(ProtectionVerification.Failures(s, true, []));
    }
    [Theory][InlineData("2001:db8::/64", "2001:db8::1234")][InlineData("2001:db8::1-2001:db8::ffff", "2001:db8::1234")]
    public void IPv6CoverageUsesIntervalsWithoutExpansion(string range, string address)
    {
        var s = State(Rule(FirewallCategory.PermanentBlacklist, [range])) with { Blacklist = [address] };
        Assert.Equal("PROTECTED", ProtectionHealth.Overall(s, Now));
    }
    [Fact] public void AdjacentNetworksCoverExpectedNetworkButGapIsNotCovered()
    {
        var s = State(Rule(FirewallCategory.PermanentBlacklist, ["203.0.113.0/25", "203.0.113.128/25"])) with { Blacklist = ["203.0.113.0/24"] };
        Assert.Equal("PROTECTED", ProtectionHealth.Overall(s, Now));
        s = s with { Firewall = s.Firewall with { PermanentBlocked = ["203.0.113.0/25", "203.0.113.192/26"] } };
        Assert.Equal("ATTENTION", ProtectionHealth.Overall(s, Now));
    }
    [Theory][InlineData("action")][InlineData("direction")]
    public void WrongSemanticsDoNotInvalidateCoverageProvidedByCorrectRules(string fault)
    {
        var correct = Rule(FirewallCategory.PermanentBlacklist, ["203.0.113.10"]);
        var extra = Rule(FirewallCategory.DynamicBlocks, ["198.51.100.10"]);
        extra = fault == "action" ? extra with { Action = "Allow" } : extra with { Direction = "Outbound" };
        var s = State(correct, extra) with { Blacklist = ["203.0.113.10"] };
        Assert.Equal(0, BlockCoverage.Compare(s, Now).MissingCount); Assert.Equal("PROTECTED", ProtectionHealth.Overall(s, Now));
    }
    [Theory][InlineData(false)][InlineData(true)]
    public void NoCurrentBansDoNotBecomeAnOperationError(bool policy)
    {
        var s = State(); Assert.Empty(ProtectionVerification.OperationFailures(s, policy, []));
        Assert.Equal("READY", ProtectionHealth.Overall(s, Now)); Assert.Equal("NO_CURRENT_BLOCKS", ProtectionHealth.Enforcement(s, Now).Reason);
    }
    [Theory][InlineData(FirewallCategory.Whitelist)][InlineData(FirewallCategory.PermanentBlacklist)][InlineData(FirewallCategory.DynamicBlocks)]
    public void CorrectCoverageSurvivesUnneededNarrowRuleInAnotherFamily(FirewallCategory category)
    {
        var narrow = Rule(category == FirewallCategory.DynamicBlocks ? FirewallCategory.Whitelist : FirewallCategory.DynamicBlocks, ["198.51.100.10"]) with { ScopeVerified = false };
        var s = State(Rule(FirewallCategory.PermanentBlacklist, ["203.0.113.10"]), narrow) with { Blacklist = ["203.0.113.10"] };
        Assert.Equal("PROTECTED", ProtectionHealth.Overall(s, Now));
    }
    [Fact] public void ExactMissingIndividualAddressesRemainAvailableWhenEffectiveRuleUsesSubnet()
    {
        var s = State(Rule(FirewallCategory.PermanentBlacklist, ["203.0.113.0/25"])) with { Blacklist = ["203.0.113.10", "203.0.113.200"] };
        var d = BlockCoverage.Compare(s, Now); Assert.Null(d.EffectiveCount); Assert.Equal(1, d.MissingCount);
        Assert.Equal(["203.0.113.200"], d.Missing!); Assert.True(BlockDifferencePresentation.IsConsistent(d));
        Assert.Equal("PERMANENT_BLACKLIST_MISMATCH", ProtectionHealth.Enforcement(s, Now).Reason);
    }
    [Fact] public void DisabledDuplicateCoveredByEnabledSubnetDoesNotFabricateDisabledEnforcement()
    {
        var s = State(Rule(FirewallCategory.DynamicBlocks, ["198.51.100.0/24"]),
            Rule(FirewallCategory.DynamicBlocks, ["198.51.100.10"], 1) with { Enabled = false }) with {
            CurrentBans = new() { Available = true, ObservedAt = Now, Decisions = [new("198.51.100.10", Now.AddMinutes(-1), Now.AddHours(1))] } };
        Assert.False(s.Firewall.BlockRuleDisabled); Assert.Equal("PROTECTED", ProtectionHealth.Overall(s, Now));
    }
    [Theory][InlineData("203.0.113.10", "203.0.113.11")][InlineData("203.0.113.10", "2001:db8::/32")]
    [InlineData("203.0.113.0/24", "203.0.113.0/25")][InlineData("203.0.113.0/24", "203.0.113.255-203.0.113.0")]
    public void IncompleteOrWrongAddressFamilyIsNeverCoverageProof(string expected, string effective) => Assert.False(AddressCoverage.Covers(expected, [effective]));
    [Fact] public void AddressRowsUseTheSameSubnetProofAsProtectionHealth()
    {
        var s = State(Rule(FirewallCategory.Whitelist, ["192.0.2.0/24"]), Rule(FirewallCategory.DynamicBlocks, ["198.51.100.0/24"])) with {
            Whitelist = ["192.0.2.10"], CurrentBans = new() { Available = true, ObservedAt = Now, Decisions = [new("198.51.100.10", Now.AddMinutes(-1), Now.AddHours(1))] } };
        Assert.Contains("✓", AddressPresentation.Whitelist(s, []).Single().State);
        Assert.Equal("●", AddressPresentation.Blocked(s).Single(x => x.Address == "198.51.100.10").State);
    }
}
