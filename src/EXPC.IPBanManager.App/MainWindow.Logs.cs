using EXPC.IPBanManager.Infrastructure.Windows;
using System.IO;

namespace EXPC.IPBanManager.App;

public partial class MainWindow
{
    private LogWindow? fullLogWindow;
    private string? logFixtureDirectory;

    private void OpenIntegratedLog(LogSource source)
    {
        try
        {
            manager.Log("INFO", "Button operation: integrated log viewer");
            if (fullLogWindow == null)
            {
                // Production sources stay canonical. Explicit smoke uses only synthetic fixtures.
                Func<string> applicationPath = logFixtureDirectory == null
                    ? () => manager.ApplicationLog.EnsureFile()
                    : () => Path.Combine(logFixtureDirectory, "application.txt");
                string nativePath = logFixtureDirectory == null ? Path.Combine(Paths.Install, "logfile.txt")
                    : Path.Combine(logFixtureDirectory, "native.txt");
                fullLogWindow = new(applicationPath, nativePath, manager.Log, smoke) { Owner = this };
                fullLogWindow.Closed += (_, _) => fullLogWindow = null;
            }
            fullLogWindow.SelectSource(source);
            fullLogWindow.Show(); // Not ShowDialog: main workflow remains interactive.
            fullLogWindow.Activate();
        }
        catch (Exception ex) { ReportException(L.Get("UI069"), ex); }
    }
}
