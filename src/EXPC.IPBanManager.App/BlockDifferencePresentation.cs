using EXPC.IPBanManager.Core;

namespace EXPC.IPBanManager.App;

// UI validation only: never repairs or substitutes the authoritative coverage sets/counts.
public static class BlockDifferencePresentation
{
    public static bool IsBlockIssue(string code) => code is "PERMANENT_BLACKLIST_MISMATCH" or "DYNAMIC_ENFORCEMENT_MISSING" or "DYNAMIC_RULE_DISABLED" or "TRUSTED_LIST_MISMATCH";
    public static bool HasDetails(BlockCoverageDelta delta) => delta.Expected.Length > 0 || delta.Effective is { Length: > 0 };
    public static bool IsConsistent(BlockCoverageDelta delta)
    {
        if (delta.Expected.Distinct(StringComparer.OrdinalIgnoreCase).Count() != delta.Expected.Length ||
            delta.Effective != null && delta.Effective.Distinct(StringComparer.OrdinalIgnoreCase).Count() != delta.Effective.Length) return false;
        if (delta.Missing == null) return true; // Unknown is not zero and is not an arithmetic contradiction.
        if (!delta.ExpectedKnown) return false;
        if (delta.Effective == null) return false;
        var actualMissing = delta.Expected.Where(x => !AddressCoverage.Covers(x, delta.Effective)).ToHashSet(StringComparer.OrdinalIgnoreCase);
        return actualMissing.SetEquals(delta.Missing) && delta.MissingCount == actualMissing.Count;
    }
}
