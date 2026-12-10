using EXPC.IPBanManager.Core;
using System.Text;

namespace EXPC.IPBanManager.Infrastructure.Windows;

public sealed record RejectedTrustedEntry(int Entry, string Value);
public sealed record TrustedTextImport(string[] Addresses, RejectedTrustedEntry[] Invalid, int Duplicates)
{
    public int Skipped => Invalid.Length + Duplicates;
}

// Runtime-only TXT exchange. No reference to IPBan config, service or Recovery.
public static class TrustedTextFile
{
    public const int MaximumBytes = 64 * 1024;
    private static readonly UTF8Encoding Utf8 = new(false, true);

    public static TrustedTextImport Parse(ReadOnlySpan<byte> bytes)
    {
        if (bytes.Length > MaximumBytes) throw new InvalidDataException("Trusted TXT exceeds 64 KiB.");
        if (bytes.StartsWith(new byte[] { 0xEF, 0xBB, 0xBF })) bytes = bytes[3..];
        var tokens = Utf8.GetString(bytes).Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)
            .SelectMany(part => part.Split([',', ';'], StringSplitOptions.RemoveEmptyEntries));
        var accepted = new HashSet<string>(StringComparer.Ordinal);
        var invalid = new List<RejectedTrustedEntry>();
        int duplicates = 0, index = 0;
        foreach (string token in tokens)
        {
            index++;
            if (!ConfigDocument.IsIPv4(token)) invalid.Add(new(index, token));
            else if (!accepted.Add(token)) duplicates++;
        }
        return new(accepted.Order(StringComparer.Ordinal).ToArray(), invalid.ToArray(), duplicates);
    }

    public static TrustedTextImport Read(string path)
    {
        AssertTxt(path);
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        if (stream.Length > MaximumBytes) throw new InvalidDataException("Trusted TXT exceeds 64 KiB.");
        var bytes = new byte[checked((int)stream.Length)]; stream.ReadExactly(bytes);
        return Parse(bytes);
    }

    public static byte[] Export(IEnumerable<string> addresses)
    {
        var valid = TrustedPresetStore.ValidateAddresses(addresses);
        return Utf8.GetBytes(valid.Length == 0 ? "" : string.Join("\r\n", valid) + "\r\n");
    }

    public static void Write(string path, IEnumerable<string> addresses)
    {
        AssertTxt(path);
        var content = Export(addresses);
        string full = Path.GetFullPath(path);
        Paths.AssertOrdinaryDirectory(Path.GetDirectoryName(full)!);
        if (Paths.Exists(full) && (File.GetAttributes(full) & FileAttributes.ReparsePoint) != 0)
            throw new IOException("TXT reparse target is not permitted.");
        string temporary = full + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            using (var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            { stream.Write(content); stream.Flush(true); }
            File.Move(temporary, full, true);
        }
        finally { if (File.Exists(temporary)) File.Delete(temporary); }
    }

    private static void AssertTxt(string path)
    {
        if (!Path.IsPathFullyQualified(path) || !Path.GetExtension(path).Equals(".txt", StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException("An absolute TXT path is required.", nameof(path));
    }
}
