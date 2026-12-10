using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32.SafeHandles;

namespace EXPC.IPBanManager.App;

public sealed record LogReadResult(IReadOnlyList<PresentedLogEntry> Entries, bool Success, bool Unavailable,
    bool IsPartial, string Message, long BytesRead, long SourceLength);

public sealed class LogReadService
{
    private readonly Func<string> applicationPath;
    private readonly string nativePath;
    private readonly int tailBytes;
    private readonly int maximumFullBytes;
    public const int MaximumEntries = 50000;

    public LogReadService(Func<string> applicationPath, string nativePath, int tailBytes = 262144, int maximumFullBytes = 16777216)
    {
        this.applicationPath = applicationPath ?? throw new ArgumentNullException(nameof(applicationPath));
        this.nativePath = ValidatePath(nativePath);
        if (tailBytes < 16 || maximumFullBytes < tailBytes || maximumFullBytes > 67108864)
            throw new ArgumentOutOfRangeException(nameof(tailBytes), "Log read limits must be ordered and at most 64 MiB.");
        this.tailBytes = tailBytes;
        this.maximumFullBytes = maximumFullBytes;
    }

    public string GetPath(LogSource source) => source == LogSource.Application ? ValidatePath(applicationPath()) : nativePath;

    private static string ValidatePath(string path)
    {
        if (!Path.IsPathFullyQualified(path)) throw new ArgumentException("Log source requires an absolute path.", nameof(path));
        return Path.GetFullPath(path);
    }

    // Opening, decoding and parsing all run off the UI thread, including immediately completed reads.
    public Task<LogReadResult> ReadAsync(LogSource source, bool full = false, CancellationToken cancellationToken = default) =>
        Task.Run(() => ReadCoreAsync(source, full, cancellationToken), cancellationToken);

    private async Task<LogReadResult> ReadCoreAsync(LogSource source, bool full, CancellationToken cancellationToken)
    {
        try
        {
            string path = GetPath(source);
            await using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete,
                65536, FileOptions.Asynchronous | FileOptions.SequentialScan);
            long length = stream.Length;
            byte[] header = new byte[4];
            int headerCount = await stream.ReadAsync(header, cancellationToken).ConfigureAwait(false);
            var (encoding, unit, preamble) = DetectEncoding(header, headerCount);
            int budget = full ? maximumFullBytes : tailBytes;
            long offset = Math.Max(preamble, length - budget);
            if (unit > 1) offset += (unit - (offset - preamble) % unit) % unit;
            offset = Math.Min(offset, length);
            stream.Position = offset;
            byte[] bytes = new byte[checked((int)(length - offset))];
            int read = 0;
            while (read < bytes.Length)
            {
                cancellationToken.ThrowIfCancellationRequested();
                int count = await stream.ReadAsync(bytes.AsMemory(read), cancellationToken).ConfigureAwait(false);
                if (count == 0) break;
                read += count;
            }
            bool partial = offset > preamble || read < bytes.Length;
            int skip = 0;
            if (unit == 1 && offset > preamble)
                while (skip < read && (bytes[skip] & 0xC0) == 0x80) skip++;
            string text = encoding.GetString(bytes, skip, read - skip);
            if (offset > preamble)
            {
                int end = text.IndexOfAny(['\r', '\n']);
                // If the entire bounded tail belongs to one huge line, keep its suffix, with IsPartial explicitly set.
                if (end >= 0 && end < text.Length - 1)
                {
                    int next = end + 1;
                    if (text[end] == '\r' && next < text.Length && text[next] == '\n') next++;
                    if (next < text.Length) text = text[next..];
                }
            }
            cancellationToken.ThrowIfCancellationRequested();
            int lineCount = CountLines(text);
            var entries = LogPresentation.Parse(text, source, MaximumEntries);
            partial |= lineCount > MaximumEntries;
            cancellationToken.ThrowIfCancellationRequested();
            string message = partial
                ? full ? L.Get("UI053") + (maximumFullBytes / 1048576d).ToString("0.##", System.Globalization.CultureInfo.InvariantCulture) + L.Get("UI054")
                       : L.Get("UI055")
                : L.Get("UI056");
            return new(entries, true, false, partial, message, read, length);
        }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
        {
            return new([], false, true, false, source == LogSource.Native ? "— IPBan log unavailable" : "⚠ Application log unavailable", 0, 0);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or System.Security.SecurityException or NotSupportedException)
        {
            // Do not leak source paths, runtime IPs or exception payloads into the GUI operation log.
            return new([], false, false, false, L.Format("ReadError", ex.GetType().Name, ex.HResult), 0, 0);
        }
    }

    private static (Encoding Encoding, int Unit, int Preamble) DetectEncoding(byte[] bytes, int count)
    {
        if (count >= 4 && bytes[0] == 0xFF && bytes[1] == 0xFE && bytes[2] == 0 && bytes[3] == 0)
            return (new UTF32Encoding(false, false), 4, 4);
        if (count >= 4 && bytes[0] == 0 && bytes[1] == 0 && bytes[2] == 0xFE && bytes[3] == 0xFF)
            return (new UTF32Encoding(true, false), 4, 4);
        if (count >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF) return (new UTF8Encoding(false), 1, 3);
        if (count >= 2 && bytes[0] == 0xFF && bytes[1] == 0xFE) return (Encoding.Unicode, 2, 2);
        if (count >= 2 && bytes[0] == 0xFE && bytes[1] == 0xFF) return (Encoding.BigEndianUnicode, 2, 2);
        return (new UTF8Encoding(false), 1, 0);
    }

    private static int CountLines(string text)
    {
        int count = 0;
        for (int i = 0; i < text.Length; i++)
        {
            if (text[i] == '\r') { count++; if (i + 1 < text.Length && text[i + 1] == '\n') i++; }
            else if (text[i] == '\n') count++;
        }
        return count + (text.Length > 0 && text[^1] is not ('\r' or '\n') ? 1 : 0);
    }
}

public static class LogExport
{
    public static async Task SaveAsync(string destination, string content, IEnumerable<string> protectedSourcePaths,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(content);
        if (!Path.IsPathFullyQualified(destination)) throw new ArgumentException("Log export requires an absolute destination.", nameof(destination));
        string target = Path.GetFullPath(destination);
        string[] protectedPaths = protectedSourcePaths.Select(Path.GetFullPath).ToArray();
        if (protectedPaths.Any(path => string.Equals(path, target, StringComparison.OrdinalIgnoreCase)))
            throw new IOException("Log export cannot replace a source log.");
        string directory = Path.GetDirectoryName(target) ?? throw new ArgumentException("Export directory is missing.", nameof(destination));
        AssertOrdinaryPath(target);
        if (!Directory.Exists(directory)) throw new DirectoryNotFoundException("Export directory does not exist.");
        AssertNotSourceIdentity(target, protectedPaths);
        // Replacing the directory entry, rather than writing through it, also protects an existing source hardlink.
        string temporary = Path.Combine(directory, ".expc-log-export-" + Guid.NewGuid().ToString("N") + ".tmp");
        try
        {
            await using (var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None, 65536, FileOptions.Asynchronous))
            await using (var writer = new StreamWriter(stream, new UTF8Encoding(false)))
            {
                await writer.WriteAsync(content.AsMemory(), cancellationToken).ConfigureAwait(false);
                await writer.FlushAsync(cancellationToken).ConfigureAwait(false);
            }
            cancellationToken.ThrowIfCancellationRequested();
            AssertOrdinaryPath(target);
            AssertNotSourceIdentity(target, protectedPaths);
            if (File.Exists(target)) File.Replace(temporary, target, null);
            else File.Move(temporary, target);
        }
        finally
        {
            if (File.Exists(temporary)) File.Delete(temporary);
        }
    }

    private static void AssertOrdinaryPath(string path)
    {
        string? current = path;
        while (!string.IsNullOrEmpty(current))
        {
            try
            {
                if ((File.GetAttributes(current) & FileAttributes.ReparsePoint) != 0)
                    throw new IOException("Log export does not follow reparse points.");
            }
            catch (FileNotFoundException) { }
            catch (DirectoryNotFoundException) { }
            current = Path.GetDirectoryName(current);
        }
    }

    private static void AssertNotSourceIdentity(string target, string[] sources)
    {
        var targetIdentity = Identity(target);
        if (targetIdentity != null && sources.Any(source => Identity(source) == targetIdentity))
            throw new IOException("Log export cannot replace a source log alias.");
    }

    private static (uint Volume, uint High, uint Low)? Identity(string path)
    {
        if (!File.Exists(path)) return null;
        using var handle = File.OpenHandle(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        if (!GetFileInformationByHandle(handle, out var info))
            throw new IOException("Log export could not verify destination identity.", Marshal.GetExceptionForHR(Marshal.GetHRForLastWin32Error()));
        return (info.VolumeSerialNumber, info.FileIndexHigh, info.FileIndexLow);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct FileIdentity
    {
        public uint Attributes;
        public System.Runtime.InteropServices.ComTypes.FILETIME Creation;
        public System.Runtime.InteropServices.ComTypes.FILETIME Access;
        public System.Runtime.InteropServices.ComTypes.FILETIME Write;
        public uint VolumeSerialNumber;
        public uint FileSizeHigh;
        public uint FileSizeLow;
        public uint NumberOfLinks;
        public uint FileIndexHigh;
        public uint FileIndexLow;
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetFileInformationByHandle(SafeFileHandle file, out FileIdentity information);
}
