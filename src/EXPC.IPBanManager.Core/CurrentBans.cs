using System.Globalization;
using System.Text.RegularExpressions;

namespace EXPC.IPBanManager.Core;

public sealed record TemporaryBan(string Address, DateTimeOffset StartedAt, DateTimeOffset ExpiresAt);

// Expected current bans from timestamped native decisions with explicit duration, independent
// of Firewall inventory. Never promote an undated/unknown-duration history row to current state.
public sealed record CurrentBanState
{
    public DateTimeOffset? ObservedAt { get; init; }
    public bool Available { get; init; }
    public TemporaryBan[] Decisions { get; init; } = [];
    public TemporaryBan[] Active(DateTimeOffset now) => Decisions.Where(x => x.StartedAt <= now && x.ExpiresAt > now).ToArray();
    public bool Stale(DateTimeOffset now) => ObservedAt.HasValue && now - ObservedAt > TimeSpan.FromSeconds(65);
    public static string[] Required(Snapshot s, DateTimeOffset now) => s.CurrentBans.Active(now).Select(x => x.Address)
        .Concat(s.Blacklist).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
    public static string[] VisibleAddresses(Snapshot s, DateTimeOffset now) => s.Firewall.Blocked
        .Concat(s.CurrentBans.Active(now).Select(x => x.Address)).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
}

public static partial class CurrentBanParser
{
    [GeneratedRegex(@"(?:ban\s+duration|duration|ban\s*time)\s*[:=]?\s*(\d[\d:.]*)", RegexOptions.IgnoreCase)]
    private static partial Regex Duration();

    public static CurrentBanState Read(IEnumerable<string> lines, DateTimeOffset now, CurrentBanState? previous = null)
    {
        // Rotation/tailing must not erase a still-unexpired decision already observed by this session.
        // A subsequent explicit unban or the expiry clears it. No runtime cache is written to source.
        var decisions = (previous?.Active(now) ?? []).ToDictionary(x => x.Address, StringComparer.OrdinalIgnoreCase);
        foreach (var item in lines.Select(line => (Line: line, Evidence: ActivityParser.Parse(line)))
            .Where(x => x.Evidence != null && x.Evidence.At <= now).OrderBy(x => x.Evidence!.At))
        {
            var e = item.Evidence!;
            if (decisions.TryGetValue(e.Address, out var known) && e.At < known.StartedAt) continue;
            if (e.Stage == ActivityStage.Unblocked) decisions.Remove(e.Address);
            else if (e.Stage == ActivityStage.Ban)
            {
                // A later unsupported decision invalidates an older inferred expiry for this address.
                decisions.Remove(e.Address);
                if (TryDuration(Duration().Match(item.Line).Groups[1].Value, out var duration))
                    decisions[e.Address] = new(e.Address, e.At, e.At + duration);
            }
        }
        return new() { Available = true, ObservedAt = now,
            Decisions = decisions.Values.Where(x => x.ExpiresAt > now).ToArray() };
    }

    public static bool TryDuration(string value, out TimeSpan duration)
    {
        duration = default;
        if (value.LastIndexOf('.') > value.IndexOf(':') && value.Contains(':'))
            return TimeSpan.TryParseExact(value, "c", CultureInfo.InvariantCulture, out duration) &&
                duration > TimeSpan.Zero && duration <= TimeSpan.FromDays(366);
        string[] parts = value.Replace('.', ':').Split(':');
        if (parts.Length is not (3 or 4) || parts.Any(p => !int.TryParse(p, NumberStyles.None, CultureInfo.InvariantCulture, out _))) return false;
        var n = parts.Select(int.Parse).ToArray();
        if (n[^1] >= 60 || n[^2] >= 60 || parts.Length == 4 && n[1] >= 24) return false;
        double seconds = n[^1] + n[^2] * 60d + n[^3] * 3600d + (parts.Length == 4 ? n[0] * 86400d : 0);
        if (seconds <= 0 || seconds > TimeSpan.FromDays(366).TotalSeconds) return false;
        duration = TimeSpan.FromSeconds(seconds); return true;
    }
}
