using System.Text.RegularExpressions;

namespace EXPC.IPBanManager.Core;

public static partial class Versions
{
    [GeneratedRegex(@"(?:^|[^0-9])(\d+)[._](\d+)[._](\d+)(?:[._](\d+))?")]
    private static partial Regex Pattern();
    public static string Display(string? informationalVersion) => Parse(informationalVersion)?.ToString(3) ?? (informationalVersion == "—" ? "—" : "UNKNOWN");
    public static Version? Parse(string? value)
    {
        var m = Pattern().Match(value ?? "");
        return m.Success && int.TryParse(m.Groups[1].Value, out var a) && int.TryParse(m.Groups[2].Value, out var b) && int.TryParse(m.Groups[3].Value, out var c) && int.TryParse(m.Groups[4].Success ? m.Groups[4].Value : "0", out var d) ? new(a, b, c, d) : null;
    }
    public static string Decision(string installed, string latest)
    {
        var a = Parse(installed); var b = Parse(latest);
        if (a == null || b == null) return "UNKNOWN";
        return a == b ? "UP TO DATE" : a > b ? "NO DOWNGRADE" : "UPDATE AVAILABLE";
    }
}
public static partial class BanParser
{
    [GeneratedRegex(@"\b(?:\d{1,3}\.){3}\d{1,3}\b")]
    public static partial Regex AddressPattern();
    [GeneratedRegex(@"\d{4}-\d{2}-\d{2}[ T]\d{2}:\d{2}:\d{2}")]
    private static partial Regex Timestamp();
    [GeneratedRegex(@"(?:count|failed\s*login\s*count)\s*[:=]?\s*(\d+)|(\d+)\s*(?:failures|failed)", RegexOptions.IgnoreCase)]
    private static partial Regex CountPattern();
    [GeneratedRegex(@"(?:duration|ban\s*time)\s*[:=]?\s*([\d:.]+)|\b(\d{2}:\d{2}:\d{2}(?::\d{2})?)\b", RegexOptions.IgnoreCase)]
    private static partial Regex DurationPattern();
    public static BanRecord? Parse(string line)
    {
        string action = line.Contains("Unbanning ip address", StringComparison.OrdinalIgnoreCase) ? "UNBANNED" : line.Contains("Banning ip address", StringComparison.OrdinalIgnoreCase) ? "BANNED" : line.Contains("Preparing ip address", StringComparison.OrdinalIgnoreCase) ? "PREPARING" : line.Contains("Firewall entries updated", StringComparison.OrdinalIgnoreCase) ? "FIREWALL" : "";
        if (action.Length == 0) return null;
        var count = CountPattern().Match(line); var duration = DurationPattern().Match(Timestamp().Replace(line, ""));
        return new(Timestamp().Match(line).Value, AddressPattern().Match(line).Value, count.Groups[1].Success ? count.Groups[1].Value : count.Groups[2].Value, duration.Groups[1].Success ? duration.Groups[1].Value : duration.Groups[2].Value, action);
    }
    public static string Redact(string message) => AddressPattern().Replace(message, "[IP]");
}
public static class UnbanWait
{
    public static async Task<bool> UntilAsync(Func<Task<(bool InboxExists, bool Blocked)>> probe, TimeSpan timeout, TimeSpan interval)
    {
        var started = System.Diagnostics.Stopwatch.StartNew();
        do
        {
            var status = await probe();
            if (!status.InboxExists && !status.Blocked) return true;
            if (started.Elapsed >= timeout) return false;
            await Task.Delay(interval);
        } while (true);
    }
}
