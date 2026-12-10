using EXPC.IPBanManager.Core;
using EXPC.IPBanManager.Infrastructure.Windows;
using System.Diagnostics;
using Xunit;

namespace EXPC.IPBanManager.Tests;

// Integration is restricted to child processes created by this test. No IPBan service or installation.
public sealed class NativeProcessReleaseTests
{
    private sealed class OwnChild : IDisposable
    {
        public Process Process { get; }
        public string Image { get; } = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), @"WindowsPowerShell\v1.0\powershell.exe");
        public OwnChild(string before = "", string after = "")
        {
            var start = new ProcessStartInfo(Image) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true };
            foreach (string arg in new[] { "-NoLogo", "-NoProfile", "-NonInteractive", "-Command", "$ErrorActionPreference='Stop'; " + before + "; [Console]::WriteLine('READY'); [Console]::ReadLine() | Out-Null; " + after }) start.ArgumentList.Add(arg);
            Process = Process.Start(start)!;
        }
        public async Task Ready() => Assert.Equal("READY", await Process.StandardOutput.ReadLineAsync().WaitAsync(TimeSpan.FromSeconds(10)));
        public async Task Release() { if (!Process.HasExited) { await Process.StandardInput.WriteLineAsync(); await Process.StandardInput.FlushAsync(); } }
        public void Dispose()
        {
            try
            {
                if (!Process.HasExited)
                {
                    Process.StandardInput.Close();
                    if (!Process.WaitForExit(5000)) Process.Kill(); // Only this test's owned child, never discovery/name matching.
                    Process.WaitForExit(5000);
                }
            }
            finally { Process.Dispose(); }
        }
    }
    [Fact] public async Task NativeHandleWaitsForRealDelayedChildExit()
    {
        using var child = new OwnChild(); await child.Ready();
        using var tracked = IdentifiedProcess.Open(child.Process.Id, child.Image)!;
        Assert.False(tracked.HasExited); Assert.False(await tracked.WaitForExitAsync(TimeSpan.FromMilliseconds(30)));
        var wait = tracked.WaitForExitAsync(TimeSpan.FromSeconds(5)); Assert.False(wait.IsCompleted);
        await child.Release(); Assert.True(await wait); Assert.True(tracked.HasExited);
    }
    [Fact] public async Task WrongExpectedImageCannotTerminateRealChild()
    {
        using var child = new OwnChild(); await child.Ready();
        using var tracked = IdentifiedProcess.Open(child.Process.Id, Paths.Exe)!;
        Assert.Throws<LifecycleException>(() => tracked.TerminateConfirmed()); Assert.False(child.Process.HasExited);
        await child.Release(); Assert.True(await tracked.WaitForExitAsync(TimeSpan.FromSeconds(5)));
    }
    [Fact] public async Task PositivelyIdentifiedOwnedChildIsTerminatedAndExitConfirmed()
    {
        using var child = new OwnChild(); await child.Ready();
        using var tracked = IdentifiedProcess.Open(child.Process.Id, child.Image)!;
        Assert.False(await tracked.WaitForExitAsync(TimeSpan.FromMilliseconds(30)));
        tracked.TerminateConfirmed(); Assert.True(await tracked.WaitForExitAsync(TimeSpan.FromSeconds(5))); Assert.True(tracked.HasExited);
        tracked.TerminateConfirmed(); // Already exited: no new PID lookup or termination.
    }
    [Fact] public async Task CrossProcessDatabaseHandleMustBeReleasedBeforeFileGatePasses()
    {
        var root = new DirectoryInfo(AppContext.BaseDirectory);
        while (root != null && !File.Exists(Path.Combine(root.FullName, "EXPC-IPBan.sln"))) root = root.Parent;
        string directory = Path.Combine(root!.FullName, "artifacts", "test-fixtures", "child-lock-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory); string database = Path.Combine(directory, "ipban.sqlite"); File.WriteAllText(database, "synthetic bytes");
        try
        {
            using var child = new OwnChild("$db=[IO.File]::Open('" + database.Replace("'", "''") + "',[IO.FileMode]::Open,[IO.FileAccess]::ReadWrite,[IO.FileShare]::None)", "$db.Dispose()");
            await child.Ready(); using var tracked = IdentifiedProcess.Open(child.Process.Id, child.Image)!;
            var error = await Assert.ThrowsAsync<LifecycleException>(() => InstallationFiles.WaitReleasedAsync(directory, TimeSpan.FromMilliseconds(30)));
            Assert.Equal(database, error.ResourcePath);
            var wait = InstallationFiles.WaitReleasedAsync(directory, TimeSpan.FromSeconds(5)); Assert.False(wait.IsCompleted);
            await child.Release(); Assert.True(await tracked.WaitForExitAsync(TimeSpan.FromSeconds(5))); await wait;
            Assert.Equal("synthetic bytes", File.ReadAllText(database));
        }
        finally { Directory.Delete(directory, true); }
    }
}
