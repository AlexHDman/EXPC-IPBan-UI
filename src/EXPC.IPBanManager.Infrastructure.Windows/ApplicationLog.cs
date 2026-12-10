using EXPC.IPBanManager.Core;
using System.Text;
using System.Text.RegularExpressions;

namespace EXPC.IPBanManager.Infrastructure.Windows;

public sealed class ApplicationLog
{
    private readonly object sync = new();
    private readonly Func<DateTimeOffset> clock;
    public string DirectoryPath { get; }
    public string FilePath => Path.Combine(DirectoryPath, $"EXPC-IPBanManager_{clock():yyyy-MM-dd}.log");
    public event Action<LogEntry>? Written;
    public string? LastWriteError { get; private set; }
    public Func<string, string>? MessageFormatter { get; set; }

    public ApplicationLog(string? directory = null, Func<DateTimeOffset>? clock = null)
    {
        DirectoryPath = directory ?? Path.Combine(Paths.Data, "Logs");
        if (!Path.IsPathFullyQualified(DirectoryPath)) throw new ArgumentException("Application log requires an absolute path.", nameof(directory));
        this.clock = clock ?? (() => DateTimeOffset.Now);
    }

    public string EnsureFile()
    {
        lock (sync)
        {
            var path = FilePath;
            using var stream = OpenAppend(path);
            return path;
        }
    }

    private FileStream OpenAppend(string path)
    {
        Paths.AssertOrdinaryDirectory(DirectoryPath);
        Directory.CreateDirectory(DirectoryPath);
        if (Paths.Exists(path) && (File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0)
            throw new IOException("Application log must not be a reparse point.");
        return new FileStream(path, FileMode.Append, FileAccess.Write, FileShare.ReadWrite);
    }

    public void StartSession(string version, bool elevated)
    {
        EnsureFile();
        if (!Write("INFO", "Application started") ||
            !Write("INFO", "Application version: " + version) ||
            !Write("INFO", "Elevation state: " + (elevated ? "Administrator" : "Standard user")))
            throw new IOException("Application startup log unavailable: " + LastWriteError);
    }

    public bool Write(string level, string message)
        => WriteSafe(level, Sanitize(message));

    // Only rejected, four-octet numeric input may bypass address redaction. Valid addresses,
    // arbitrary text, credentials and IP substrings retain the ordinary privacy sanitizer.
    public bool RejectedTrustedInput(int entry, string value)
    {
        bool invalidNumeric = Regex.IsMatch(value, @"\A[0-9]{1,3}(?:\.[0-9]{1,3}){3}\z") && !ConfigDocument.IsIPv4(value);
        string display = invalidNumeric ? value : Sanitize(System.Text.Json.JsonSerializer.Serialize(value));
        return WriteSafe("WARNING", $"TXT invalid entry {entry}: {display}");
    }

    private bool WriteSafe(string level, string safe)
    {
        if (level is not ("INFO" or "PASS" or "WARNING" or "ERROR")) level = "INFO";
        var time = clock();
        var entry = new LogEntry(time.ToString("HH:mm:ss"), level, MessageFormatter?.Invoke(safe) ?? safe);
        LogEntry? failure = null;
        lock (sync)
        {
            try
            {
                var path = Path.Combine(DirectoryPath, $"EXPC-IPBanManager_{time:yyyy-MM-dd}.log");
                using var stream = OpenAppend(path);
                using var writer = new StreamWriter(stream, new UTF8Encoding(false));
                writer.WriteLine($"{time:O} {level} {entry.Message}");
                writer.Flush();
                LastWriteError = null;
            }
            catch (Exception ex)
            {
                LastWriteError = $"{ex.GetType().Name} (0x{ex.HResult:X8})";
                failure = new(entry.Time, "ERROR", "Application log unavailable: " + LastWriteError);
            }
        }
        if (failure != null) Written?.Invoke(failure);
        Written?.Invoke(entry);
        return failure == null;
    }

    // Do not persist exception messages, inputs, IP addresses or credential values verbatim.
    public void Exception(string operation, Exception exception) =>
        Write("ERROR", $"{operation}: {exception.GetType().Name} (0x{exception.HResult:X8}); operation failed.");

    private static string Sanitize(string message)
    {
        var safe = Regex.Replace(message, @"-----BEGIN [^-]*PRIVATE KEY-----.*?(?:-----END [^-]*PRIVATE KEY-----|$)", "[PRIVATE KEY REDACTED]", RegexOptions.Singleline);
        safe = Regex.Replace(safe, "(?i)(\\b(?:password|passwd|token|secret|apikey|api_key|client_secret)\\b[\\\"']?\\s*[:=]\\s*)(?:\\\"[^\\\"]*\\\"|'[^']*'|[^\\s,;]+)", "$1[REDACTED]");
        return BanParser.Redact(safe).Replace('\r', ' ').Replace('\n', ' ');
    }
}
