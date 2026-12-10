using System.Globalization;
using System.Net;
using System.Text.RegularExpressions;

namespace EXPC.IPBanManager.Core;

public enum ActivityStage { Attempt, Detected, Threshold, Ban, FirewallApplied, Unblocked, EnforcementFailure }
public sealed record ActivityEvidence(DateTimeOffset At, string Address, ActivityStage Stage, int? Count = null);
public sealed record ProtectionActivity
{
    public DateTimeOffset? ObservedAt { get; init; }
    public int? FailedLogins { get; init; }
    public int? UniqueSources { get; init; }
    public bool SecurityComplete { get; init; }
    public bool NativeComplete { get; init; }
    public int? NewBans { get; init; }
    public DateTimeOffset? LastBan { get; init; }
    public string SecurityError { get; init; } = "";
    public string NativeError { get; init; } = "";
    public ActivityEvidence[] Events { get; init; } = [];
    public bool Fresh(DateTimeOffset now) => ObservedAt.HasValue && now - ObservedAt <= TimeSpan.FromSeconds(65);
}

public static partial class ActivityParser
{
    [GeneratedRegex(@"^\s*(\d{4}-\d{2}-\d{2}[ T]\d{2}:\d{2}:\d{2}(?:[.,]\d+)?(?:Z|[+-]\d{2}:\d{2})?)(?:\s|\|)")]
    private static partial Regex Timestamp();
    [GeneratedRegex(@"\b(?:count|failed login count)\s*[:=]?\s*(\d+)\b", RegexOptions.IgnoreCase)]
    private static partial Regex Count();
    public static ActivityEvidence? Parse(string line)
    {
        var stamp = Timestamp().Match(line);
        if (!stamp.Success || !DateTimeOffset.TryParse(stamp.Groups[1].Value.Replace(',', '.'), CultureInfo.InvariantCulture,
            DateTimeStyles.AssumeLocal, out var at)) return null;
        var addresses = BanParser.AddressPattern().Matches(line).Select(x => x.Value).Where(ConfigDocument.IsIPv4).Distinct().ToArray();
        // Multi-source lines and global firewall updates cannot establish per-source correlation.
        if (addresses.Length != 1) return null;
        var count = Count().Match(line);
        int? n = count.Success && int.TryParse(count.Groups[1].Value, out var parsed) ? parsed : null;
        ActivityStage? stage = line.Contains("Unbanning ip address", StringComparison.OrdinalIgnoreCase) ? ActivityStage.Unblocked :
            line.Contains("Banning ip address", StringComparison.OrdinalIgnoreCase) ? ActivityStage.Ban :
            line.Contains("Login failure", StringComparison.OrdinalIgnoreCase) ? n >= 6 ? ActivityStage.Threshold : ActivityStage.Detected : null;
        return stage.HasValue ? new(at, addresses[0], stage.Value, n) : null;
    }

    public static string? SourceAddress(string? value)
    {
        if (!IPAddress.TryParse(value, out var address)) return null;
        if (address.IsIPv4MappedToIPv6) address = address.MapToIPv4();
        return IPAddress.IsLoopback(address) || address.Equals(IPAddress.Any) || address.Equals(IPAddress.IPv6Any) ? null : address.ToString();
    }
    public static int UniqueSources(IEnumerable<string?> values) => values.Select(SourceAddress).OfType<string>().Distinct(StringComparer.OrdinalIgnoreCase).Count();
}
