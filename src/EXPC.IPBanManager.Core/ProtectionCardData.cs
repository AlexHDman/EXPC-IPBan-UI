namespace EXPC.IPBanManager.Core;

// Deliberately allowlisted aggregate DTO. No Snapshot/raw log/address arrays can reach the renderer.
public sealed record ProtectionCardData(string Machine, string Status, string IPBanVersion, bool PolicyActive,
    string EnforcementReason, int? FailedLogins, int? UniqueSources, int? ActiveBlocks, int? NewBans, DateTimeOffset At)
{
    public static ProtectionCardData From(Snapshot snapshot, string machine, DateTimeOffset now)
    {
        var enforcement = ProtectionHealth.Enforcement(snapshot, now);
        var activity = snapshot.Activity;
        string name = new(machine.Where(c => char.IsAsciiLetterOrDigit(c) || c == '-').Take(40).ToArray());
        return new(name.Length == 0 ? "SERVER" : name, ProtectionHealth.Overall(snapshot, now), snapshot.DisplayVersion, snapshot.PolicyValid,
            enforcement.Reason, activity.Fresh(now) ? activity.FailedLogins : null, activity.Fresh(now) ? activity.UniqueSources : null,
            enforcement.ActiveBlocks, activity.Fresh(now) ? activity.NewBans : null, now);
    }
}
