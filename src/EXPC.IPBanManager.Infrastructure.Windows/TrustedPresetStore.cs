using EXPC.IPBanManager.Core;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace EXPC.IPBanManager.Infrastructure.Windows;

// Private runtime data only. No bundled defaults, operational-config writes, or address logging.
public sealed class TrustedPresetStore
{
    public static string DefaultFilePath => Path.Combine(Paths.Data, "trusted-ips.local.json");
    private const int MaximumBytes = 64 * 1024;
    private readonly string mutexName;
    public string FilePath { get; }

    public TrustedPresetStore(string? filePath = null)
    {
        string path = filePath ?? DefaultFilePath;
        if (!Path.IsPathFullyQualified(path) || path.StartsWith(@"\\", StringComparison.Ordinal) || path[2..].Contains(':'))
            throw new ArgumentException("Trusted preset requires an absolute local file path.", nameof(filePath));
        FilePath = Path.GetFullPath(path);
        if (!FilePath.EndsWith(".json", StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException("Trusted preset requires a JSON file path.", nameof(filePath));
        mutexName = @"Global\EXPC.IPBanManager.TrustedPreset." + Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(FilePath.ToUpperInvariant())));
    }

    // Missing preset is normal and does not create any directories or files.
    public string[] Load() => Locked(() => Read().Addresses);
    public bool Add(string address) => Change(address, remove: false);
    public bool Remove(string address) => Change(address, remove: true);

    public int Merge(IEnumerable<string> addresses)
    {
        var imported = ValidateAddresses(addresses);
        return Locked(() =>
        {
            var before = Read();
            var next = ValidateAddresses(before.Addresses.Concat(imported));
            int added = next.Length - before.Addresses.Length;
            if (added > 0) WriteAtomic(next, before.Hash);
            return added;
        });
    }

    public static string[] ValidateAddresses(IEnumerable<string> addresses)
    {
        ArgumentNullException.ThrowIfNull(addresses);
        var values = addresses.ToArray();
        if (values.Any(value => value == null || !ConfigDocument.IsIPv4(value)))
            throw new ArgumentException("Введите IPv4 в формате a.b.c.d; CIDR, диапазоны и ведущие нули недопустимы.", nameof(addresses));
        return values.Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToArray();
    }

    private bool Change(string address, bool remove)
    {
        _ = ValidateAddresses([address]);
        return Locked(() =>
        {
            var before = Read();
            bool present = before.Addresses.Contains(address, StringComparer.Ordinal);
            if (present != remove) return false;
            var next = remove ? before.Addresses.Where(value => value != address).ToArray() : ValidateAddresses(before.Addresses.Append(address));
            WriteAtomic(next, before.Hash);
            return true;
        });
    }

    private (string[] Addresses, string? Hash) Read()
    {
        AssertSafePath();
        if (!Paths.Exists(FilePath)) return ([], null);
        using var stream = new FileStream(FilePath, FileMode.Open, FileAccess.Read, FileShare.Read);
        if (stream.Length > MaximumBytes) throw new InvalidDataException("Private trusted preset is too large.");
        using var bytes = new MemoryStream(); stream.CopyTo(bytes);
        var content = bytes.ToArray();
        return (Parse(content), Convert.ToHexString(SHA256.HashData(content)));
    }

    private static string[] Parse(byte[] content)
    {
        try
        {
            using var doc = JsonDocument.Parse(content);
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object || root.EnumerateObject().Count() != 1 ||
                !root.TryGetProperty("addresses", out var array) || array.ValueKind != JsonValueKind.Array)
                throw new InvalidDataException("Expected a private trusted preset object with an addresses array.");
            if (array.EnumerateArray().Any(entry => entry.ValueKind != JsonValueKind.String))
                throw new InvalidDataException("Private trusted preset contains a non-address entry.");
            return ValidateAddresses(array.EnumerateArray().Select(entry => entry.GetString()!));
        }
        catch (JsonException) { throw new InvalidDataException("Private trusted preset JSON is malformed; file was not changed."); }
        catch (ArgumentException) { throw new InvalidDataException("Private trusted preset contains an invalid IPv4; file was not changed."); }
    }

    private void WriteAtomic(string[] addresses, string? expectedHash)
    {
        AssertSafePath();
        string directory = Path.GetDirectoryName(FilePath)!;
        Directory.CreateDirectory(directory);
        AssertSafePath();
        string temporary = Path.Combine(directory, ".trusted-preset-" + Guid.NewGuid().ToString("N") + ".tmp");
        try
        {
            var content = JsonSerializer.SerializeToUtf8Bytes(new { addresses }, new JsonSerializerOptions { WriteIndented = true });
            if (content.Length > MaximumBytes) throw new InvalidDataException("Private trusted preset is too large.");
            using (var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            { stream.Write(content); stream.Flush(flushToDisk: true); }
            if (!Parse(File.ReadAllBytes(temporary)).SequenceEqual(addresses)) throw new IOException("Private trusted preset validation failed.");
            // Cooperating instances share the mutex. Recheck non-cooperating edits immediately before commit.
            var current = Read();
            if (current.Hash != expectedHash) throw new IOException("Private trusted preset changed externally; refresh and retry.");
            AssertSafePath();
            if (expectedHash == null) File.Move(temporary, FilePath, overwrite: false);
            else File.Replace(temporary, FilePath, destinationBackupFileName: null);
            if (BackupService.Hash(FilePath) != Convert.ToHexString(SHA256.HashData(content)))
                throw new IOException("Private trusted preset changed during verification; refresh before another edit.");
        }
        finally
        {
            if (File.Exists(temporary)) File.Delete(temporary);
        }
    }

    private void AssertSafePath()
    {
        for (string? path = FilePath; path != null; path = Path.GetDirectoryName(path))
        {
            if (!Paths.Exists(path)) continue;
            var attributes = File.GetAttributes(path);
            if ((attributes & FileAttributes.ReparsePoint) != 0) throw new IOException("Private trusted preset path contains a reparse point.");
            if (path == FilePath && (attributes & FileAttributes.Directory) != 0) throw new IOException("Private trusted preset path is a directory.");
        }
    }

    private T Locked<T>(Func<T> action)
    {
        using var mutex = new Mutex(initiallyOwned: false, mutexName);
        bool acquired = false;
        try
        {
            try { acquired = mutex.WaitOne(TimeSpan.FromSeconds(5)); }
            catch (AbandonedMutexException) { acquired = true; }
            if (!acquired) throw new IOException("Private trusted preset is busy; retry later.");
            return action();
        }
        finally { if (acquired) mutex.ReleaseMutex(); }
    }
}
