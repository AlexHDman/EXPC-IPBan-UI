namespace EXPC.IPBanManager.Core;

// Runtime evidence only; addresses are displayed on demand and never persisted by this model.
public sealed record BlockCoverageDelta(string[] Expected, string[]? Effective, string[]? Missing,
    bool ExpectedKnown, string Reason)
{
    public FirewallCategory Category { get; init; } = FirewallCategory.PermanentBlacklist;
    public string RuleFamily => FirewallRules.Family(Category) + "*";
    public string[]? Unexpected => ExpectedKnown && Effective != null ? Effective.Except(Expected, StringComparer.OrdinalIgnoreCase).ToArray() : null;
    public int? ExpectedCount => ExpectedKnown && Expected.All(AddressSet.IsAddress) ? Expected.Length : null;
    public int? EffectiveCount => Effective != null && Effective.All(AddressSet.IsAddress) ? Effective.Length : null;
    public int? MissingCount => Missing?.Length;
    public bool? CoverageComplete => ExpectedKnown && Effective != null ? Expected.All(x => AddressCoverage.Covers(x, Effective)) : null;
}

public static class BlockCoverage
{
    public static BlockCoverageDelta Compare(Snapshot s, DateTimeOffset? now = null) => Compare(s, FirewallCategory.PermanentBlacklist, now);

    public static BlockCoverageDelta[] All(Snapshot s, DateTimeOffset? now = null) =>
        Enum.GetValues<FirewallCategory>().Select(category => Compare(s, category, now)).ToArray();

    public static BlockCoverageDelta Compare(Snapshot s, FirewallCategory category, DateTimeOffset? now = null)
    {
        var at = now ?? DateTimeOffset.UtcNow;
        string[] expected = AddressSet.Normalize(category switch {
            FirewallCategory.Whitelist => s.Whitelist,
            FirewallCategory.PermanentBlacklist => s.Blacklist,
            _ => s.CurrentBans.Active(at).Select(x => x.Address) });
        bool expectedKnown = s.ConfigValid && s.Error.Length == 0 &&
            !(category == FirewallCategory.DynamicBlocks && s.CurrentBans.Active(at).Length > 0 && s.CurrentBans.Stale(at));
        var f = s.Firewall;
        string reason = !f.Readable || f.Error.Length > 0 ? "FIREWALL_UNREADABLE" :
            f.ObservedAt.HasValue && at - f.ObservedAt > TimeSpan.FromSeconds(65) ? "EVIDENCE_STALE" :
            !f.ScopeVerified ? "RULE_SCOPE_UNVERIFIED" : "";
        BlockCoverageDelta Result(string[]? effective, string[]? missing, string why) => new(expected, effective, missing, expectedKnown, why) { Category = category };
        if (reason.Length > 0) return Result(null, null, reason);
        string[] effective = AddressSet.Normalize(!f.Enabled ? [] : category switch {
            FirewallCategory.Whitelist => f.WhitelistRule ? f.Whitelist : [],
            FirewallCategory.PermanentBlacklist => f.PermanentBlacklistRule ? f.PermanentBlocked : [],
            _ => f.BlockRule ? f.Blocked : [] });
        if (!expectedKnown) return Result(effective, null, !s.ConfigValid ? "CONFIG_INVALID" : s.Error.Length > 0 ? "PROBE_ERROR" : "BAN_EVIDENCE_STALE");
        if (f.UnverifiedFamilies.Contains(category) && expected.Any(x => !AddressCoverage.Covers(x, effective)))
            return Result(null, null, "RULE_SCOPE_UNVERIFIED");
        // A configured range is not one address; do not invent its cardinality.
        if (!expected.All(AddressSet.IsAddress))
            return Result(effective, null, "BLOCK_COUNT_UNAVAILABLE");
        // Individual expected addresses can have exact missing counts even when covered by CIDR.
        return Result(effective, expected.Where(x => !AddressCoverage.Covers(x, effective)).ToArray(),
            effective.All(AddressSet.IsAddress) ? "" : "BLOCK_COUNT_UNAVAILABLE");
    }
}
