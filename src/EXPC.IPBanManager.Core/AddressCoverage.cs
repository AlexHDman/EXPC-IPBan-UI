using System.Net;
using System.Numerics;

namespace EXPC.IPBanManager.Core;

// Compare bounded intervals, never enumerate networks. Only full coverage is proof.
public static class AddressCoverage
{
    private sealed record Interval(int Bits, BigInteger First, BigInteger Last);
    public static bool Covers(string expected, IEnumerable<string> effective)
    {
        var entries = effective.ToArray();
        if (!TryInterval(expected, out var target))
            return entries.Any(x => AddressSet.Normalize(x) == AddressSet.Normalize(expected));
        var intervals = entries.Select(x => TryInterval(x, out var value) ? value : null)
            .OfType<Interval>().Where(x => x.Bits == target.Bits && x.Last >= target.First && x.First <= target.Last)
            .OrderBy(x => x.First).ThenBy(x => x.Last);
        var next = target.First;
        foreach (var interval in intervals)
        {
            if (interval.First > next) return false;
            next = BigInteger.Max(next, interval.Last + 1);
            if (next > target.Last) return true;
        }
        return false;
    }
    private static bool Address(string text, out int bits, out BigInteger value)
    {
        bits = 0; value = default;
        if (!IPAddress.TryParse(text.Trim(), out var ip)) return false;
        // Scoped addresses cannot prove global rule coverage.
        if (ip.AddressFamily == System.Net.Sockets.AddressFamily.InterNetworkV6 && ip.ScopeId != 0) return false;
        var bytes = ip.GetAddressBytes(); bits = bytes.Length * 8;
        value = new BigInteger(bytes, isUnsigned: true, isBigEndian: true); return true;
    }
    private static bool TryInterval(string text, out Interval interval)
    {
        interval = null!;
        var parts = text.Trim().Split('/');
        if (parts.Length == 2)
        {
            if (!Address(parts[0], out var bits, out var ip) || !int.TryParse(parts[1], out var prefix) || prefix < 0 || prefix > bits) return false;
            int hostBits = bits - prefix; var first = (ip >> hostBits) << hostBits;
            interval = new(bits, first, first + (BigInteger.One << hostBits) - 1); return true;
        }
        if (parts.Length != 1) return false;
        parts = text.Split('-');
        if (parts.Length == 2)
        {
            if (!Address(parts[0], out var bits, out var first) || !Address(parts[1], out var otherBits, out var last) || bits != otherBits || first > last) return false;
            interval = new(bits, first, last); return true;
        }
        if (parts.Length != 1 || !Address(text, out var singleBits, out var single)) return false;
        interval = new(singleBits, single, single); return true;
    }
}
