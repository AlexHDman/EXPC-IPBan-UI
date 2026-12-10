using System.Diagnostics;

namespace EXPC.IPBanManager.Infrastructure.Windows;

public sealed record LogOpenResult(bool Success, bool Unavailable, string Message);

public sealed class LogViewer
{
    private readonly ApplicationLog log;
    private readonly Action<ProcessStartInfo> launch;
    public string NativeLogPath { get; }

    public LogViewer(ApplicationLog log, Action<ProcessStartInfo>? launch = null, string? nativeLogPath = null)
    {
        this.log = log;
        this.launch = launch ?? (start => { using var process = Process.Start(start); });
        NativeLogPath = nativeLogPath ?? Path.Combine(Paths.Install, "logfile.txt");
        if (!Path.IsPathFullyQualified(NativeLogPath)) throw new ArgumentException("Native log requires an absolute path.", nameof(nativeLogPath));
    }

    public string NativeStatus(bool installed) => File.Exists(NativeLogPath)
        ? "IPBan logfile: " + NativeLogPath
        : installed ? "IPBan logfile: unavailable (logfile.txt not found)" : "IPBan logfile: unavailable (IPBan not installed)";

    public LogOpenResult OpenApplicationLog() => Open("Open full log", () =>
    {
        var path = log.EnsureFile();
        launch(StartInfo("notepad.exe", path));
        return "Notepad launch requested: " + path;
    });

    public LogOpenResult OpenLogsFolder() => Open("Open logs folder", () =>
    {
        log.EnsureFile();
        launch(StartInfo("explorer.exe", log.DirectoryPath));
        return "Explorer launch requested: " + log.DirectoryPath;
    });

    public LogOpenResult OpenNativeLog(bool installed)
    {
        if (!File.Exists(NativeLogPath))
        {
            var message = NativeStatus(installed) + "\nЖурнал IPBan пока недоступен. Журнал приложения работает отдельно.";
            log.Write("INFO", "Button operation: Open IPBan native log; " + message);
            return new(false, true, message);
        }
        return Open("Open IPBan native log", () =>
        {
            launch(StartInfo("notepad.exe", NativeLogPath));
            return "Notepad launch requested: " + NativeLogPath;
        });
    }

    private LogOpenResult Open(string operation, Func<string> action)
    {
        log.Write("INFO", "Button operation: " + operation);
        try { var message = action(); log.Write("PASS", "Operation result: " + message); return new(true, false, message); }
        catch (Exception ex)
        {
            log.Exception(operation, ex);
            return new(false, false, $"Не удалось открыть журнал или папку логов.\n{operation}: {ex.GetType().Name} (0x{ex.HResult:X8}).\nApplication log: {log.FilePath}");
        }
    }

    private static ProcessStartInfo StartInfo(string executable, string target) => new()
    {
        FileName = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), executable),
        Arguments = '"' + target + '"',
        UseShellExecute = true,
        WorkingDirectory = Path.GetDirectoryName(target)!
    };
}
