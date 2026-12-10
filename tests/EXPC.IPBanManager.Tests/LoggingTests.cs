using EXPC.IPBanManager.Core;
using EXPC.IPBanManager.Infrastructure.Windows;
using System.ComponentModel;
using System.Diagnostics;
using Xunit;

namespace EXPC.IPBanManager.Tests;

public class LoggingTests
{
    private static string Fixture()
    {
        var root = new DirectoryInfo(AppContext.BaseDirectory);
        while (root != null && !File.Exists(Path.Combine(root.FullName, "EXPC-IPBan.sln"))) root = root.Parent;
        Assert.NotNull(root);
        return Path.Combine(root.FullName, "artifacts", "test-fixtures", "logging-" + Guid.NewGuid().ToString("N"), "Logs with spaces");
    }

    [Theory]
    [InlineData(true, "Administrator")]
    [InlineData(false, "Standard user")]
    public void StartupCreatesLogWithoutIPBan(bool elevated, string state)
    {
        var log = new ApplicationLog(Fixture());
        Assert.False(Directory.Exists(log.DirectoryPath));
        log.StartSession("0.4.0", elevated);
        Assert.True(File.Exists(log.FilePath));
        var text = File.ReadAllText(log.FilePath);
        Assert.Contains("Application started", text);
        Assert.Contains("Application version: 0.4.0", text);
        Assert.Contains("Elevation state: " + state, text);
        Assert.StartsWith("EXPC-IPBanManager_", Path.GetFileName(log.FilePath));
    }

    [Fact]
    public void StartupAppendsAndDoesNotTruncate()
    {
        var log = new ApplicationLog(Fixture());
        log.Write("INFO", "Existing entry");
        log.StartSession("0.4.0", true);
        Assert.StartsWith("Existing entry", File.ReadAllLines(log.FilePath)[0].Split(" INFO ")[1]);
        Assert.Equal(4, File.ReadAllLines(log.FilePath).Length);
    }

    [Fact]
    public void MidnightUsesNewCurrentLog()
    {
        var time = new DateTimeOffset(2026, 10, 3, 23, 59, 59, TimeSpan.FromHours(3));
        var log = new ApplicationLog(Fixture(), () => time);
        log.Write("INFO", "Before midnight"); var previous = log.FilePath;
        time = time.AddSeconds(2); log.Write("PASS", "After midnight");
        Assert.EndsWith("2026-10-04.log", log.FilePath);
        Assert.DoesNotContain("After midnight", File.ReadAllText(previous));
        Assert.Contains("After midnight", File.ReadAllText(log.EnsureFile()));
    }

    [Fact]
    public void ConcurrentWritesAreComplete()
    {
        var log = new ApplicationLog(Fixture());
        Parallel.For(0, 80, i => Assert.True(log.Write("INFO", "Event " + i)));
        Assert.Equal(80, File.ReadAllLines(log.FilePath).Length);
    }

    [Theory]
    [InlineData("password=synthetic-value")]
    [InlineData("passwd: 'synthetic-value'")]
    [InlineData("token=synthetic-value")]
    [InlineData("secret=synthetic-value")]
    [InlineData("apikey=synthetic-value")]
    [InlineData("api_key=synthetic-value")]
    [InlineData("{\"client_secret\":\"synthetic-value\"}")]
    public void CredentialsAndIPsAreRedacted(string input)
    {
        var log = new ApplicationLog(Fixture());
        LogEntry? observed = null; log.Written += entry => observed = entry;
        Assert.True(log.Write("WARNING", input + " IP=192.0.2.10"));
        var text = File.ReadAllText(log.FilePath);
        Assert.DoesNotContain("synthetic-value", text); Assert.DoesNotContain("192.0.2.10", text);
        Assert.NotNull(observed); Assert.DoesNotContain("synthetic-value", observed.Message);
    }

    [Fact]
    public void PrivateKeyBlocksAndNewlinesAreNotPersisted()
    {
        var log = new ApplicationLog(Fixture());
        string boundary = new('-', 5);
        string fakeKey = boundary + "BEGIN RSA PRIVATE KEY" + boundary + "\nsynthetic-key-only\n" + boundary + "END RSA PRIVATE KEY" + boundary;
        log.Write("ERROR", fakeKey + "\nforged entry");
        var text = File.ReadAllText(log.FilePath);
        Assert.DoesNotContain("synthetic-key-only", text);
        Assert.Single(File.ReadAllLines(log.FilePath));
    }

    [Fact]
    public void ExceptionDetailsDoNotLeakRawPayload()
    {
        var log = new ApplicationLog(Fixture());
        log.Exception("Unit test", new IOException("synthetic-private-payload"));
        var text = File.ReadAllText(log.FilePath);
        Assert.Contains("ERROR", text); Assert.Contains("IOException", text);
        Assert.DoesNotContain("synthetic-private-payload", text);
    }

    [Fact]
    public void StartupStorageFailureIsNotSilent()
    {
        var path = Fixture(); Directory.CreateDirectory(Path.GetDirectoryName(path)!); File.WriteAllText(path, "synthetic fixture");
        var log = new ApplicationLog(path); var entries = new List<LogEntry>(); log.Written += entries.Add;
        Assert.ThrowsAny<IOException>(() => log.StartSession("0.4.0", false));
        Assert.False(log.Write("INFO", "Attempt"));
        Assert.NotNull(log.LastWriteError);
        Assert.Contains(entries, e => e.Level == "ERROR" && e.Message.Contains("Application log unavailable"));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void OpenApplicationCreatesMissingFileAndQuotesAbsolutePath(bool deletedAfterStartup)
    {
        var log = new ApplicationLog(Fixture());
        if (deletedAfterStartup) { log.StartSession("0.4.0", false); File.Delete(log.FilePath); }
        ProcessStartInfo? invoked = null;
        var viewer = new LogViewer(log, start => { Assert.True(File.Exists(log.FilePath)); invoked = start; });
        Assert.True(viewer.OpenApplicationLog().Success);
        Assert.NotNull(invoked); Assert.True(invoked.UseShellExecute);
        Assert.True(Path.IsPathFullyQualified(invoked.FileName));
        Assert.Equal("notepad.exe", Path.GetFileName(invoked.FileName));
        Assert.Equal('"' + log.FilePath + '"', invoked.Arguments);
        Assert.Contains("Operation result:", File.ReadAllText(log.FilePath));
    }

    [Fact]
    public void OpenFolderCreatesDirectoryAndUsesExplorer()
    {
        var log = new ApplicationLog(Fixture()); ProcessStartInfo? invoked = null;
        var viewer = new LogViewer(log, start => invoked = start);
        Assert.True(viewer.OpenLogsFolder().Success); Assert.True(Directory.Exists(log.DirectoryPath));
        Assert.NotNull(invoked); Assert.True(invoked.UseShellExecute);
        Assert.True(Path.IsPathFullyQualified(invoked.FileName));
        Assert.Equal("explorer.exe", Path.GetFileName(invoked.FileName));
        Assert.Equal('"' + log.DirectoryPath + '"', invoked.Arguments);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void LaunchFailureReturnsErrorAndRecordsOperation(bool folder)
    {
        var log = new ApplicationLog(Fixture());
        var viewer = new LogViewer(log, _ => throw new Win32Exception(2));
        var result = folder ? viewer.OpenLogsFolder() : viewer.OpenApplicationLog();
        Assert.False(result.Success); Assert.False(result.Unavailable);
        Assert.Contains("Win32Exception", result.Message);
        var text = File.ReadAllText(log.FilePath); Assert.Contains("ERROR", text); Assert.Contains("operation failed", text);
        Assert.DoesNotContain(" PASS ", text);
    }

    [Theory]
    [InlineData(false, "IPBan not installed")]
    [InlineData(true, "logfile.txt not found")]
    public void MissingNativeLogIsInformationalAndNotCreated(bool installed, string reason)
    {
        var log = new ApplicationLog(Fixture()); var path = Path.Combine(log.DirectoryPath, "missing-native", "logfile.txt");
        var viewer = new LogViewer(log, _ => Assert.Fail("Must not launch absent native log"), path);
        var result = viewer.OpenNativeLog(installed);
        Assert.False(result.Success); Assert.True(result.Unavailable); Assert.Contains(reason, result.Message);
        Assert.False(File.Exists(path)); Assert.False(Directory.Exists(Path.GetDirectoryName(path)));
        Assert.DoesNotContain(" ERROR ", File.ReadAllText(log.FilePath));
    }

    [Fact]
    public void ExistingNativeLogIsOpenedWithoutModification()
    {
        var log = new ApplicationLog(Fixture()); log.EnsureFile();
        var path = Path.Combine(log.DirectoryPath, "native-test.txt"); File.WriteAllText(path, "synthetic native log");
        ProcessStartInfo? invoked = null; var viewer = new LogViewer(log, start => invoked = start, path);
        Assert.True(viewer.OpenNativeLog(true).Success); Assert.NotNull(invoked);
        Assert.Equal('"' + path + '"', invoked.Arguments); Assert.Equal("synthetic native log", File.ReadAllText(path));
    }

    [Fact]
    public void RelativePathsAreRejected()
    {
        Assert.Throws<ArgumentException>(() => new ApplicationLog("relative"));
        Assert.Throws<ArgumentException>(() => new LogViewer(new ApplicationLog(Fixture()), nativeLogPath: "relative.txt"));
    }
}
