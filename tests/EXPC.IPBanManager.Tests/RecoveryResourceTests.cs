using EXPC.IPBanManager.Core;
using EXPC.IPBanManager.Infrastructure.Windows;
using System.Diagnostics;
using Xunit;

namespace EXPC.IPBanManager.Tests;

public sealed class RecoveryResourceTests
{
    private sealed class Fixture : IDisposable
    {
        public string Root { get; } = FixtureRoot();
        public string Install => Path.Combine(Root, "install");
        public string Data => Path.Combine(Root, "data");
        public Fixture() { Directory.CreateDirectory(Install); File.WriteAllText(Path.Combine(Install, "ipban.config"), "<configuration><appSettings /></configuration>"); File.WriteAllText(Path.Combine(Install, "ipban.sqlite"), "synthetic database bytes"); }
        public void Dispose() => Directory.Delete(Root, true);
        private static string FixtureRoot()
        {
            var root = new DirectoryInfo(AppContext.BaseDirectory);
            while (root != null && !File.Exists(Path.Combine(root.FullName, "EXPC-IPBan.sln"))) root = root.Parent;
            return Path.Combine(root!.FullName, "artifacts", "test-fixtures", "resource-" + Guid.NewGuid().ToString("N"));
        }
    }
    [Theory]
    [InlineData("ipban.sqlite")][InlineData("ipban.sqlite-wal")][InlineData("ipban.config")]
    [InlineData("DigitalRuby.IPBan.exe")][InlineData("runtime.dll")][InlineData("native/other.dll")]
    public async Task PersistentLockReportsExactPathAndNeverChangesFiles(string name)
    {
        using var f = new Fixture(); string path = Path.Combine(f.Install, name);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!); File.WriteAllText(path, "unchanged fixture");
        using (var locked = new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            var error = await Assert.ThrowsAsync<LifecycleException>(() => InstallationFiles.WaitReleasedAsync(f.Install, TimeSpan.FromMilliseconds(30)));
            Assert.True(error.FileLocked); Assert.Equal(path.Replace('/', '\\'), error.ResourcePath);
            Assert.Equal("Waiting for file handles", error.Stage);
            Assert.False(Directory.Exists(f.Data));
        }
        Assert.Equal("unchanged fixture", File.ReadAllText(path));
    }
    [Fact] public async Task TransientSqliteLockRetriesThenPermitsConsistentBackup()
    {
        using var f = new Fixture(); string db = Path.Combine(f.Install, "ipban.sqlite");
        using var held = new FileStream(db, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
        var wait = InstallationFiles.WaitReleasedAsync(f.Install, TimeSpan.FromSeconds(2));
        Assert.False(wait.IsCompleted); held.Dispose(); await wait;
        var backup = new BackupService(f.Install, f.Data).Create("Recovery", "synthetic", new() { Service = new(true, "Stopped") });
        BackupService.Verify(backup); Assert.True(backup.Manifest.Quiescent);
        Assert.Equal(File.ReadAllBytes(db), File.ReadAllBytes(Path.Combine(backup.Directory, "ipban.sqlite")));
    }
    [Fact] public void RecoveryNeverCopiesDatabaseFromRunningOrLingeringProcess()
    {
        using var f = new Fixture(); var backups = new BackupService(f.Install, f.Data);
        foreach (var state in new[] { new Snapshot { Service = new(true, "Running") }, new Snapshot { Service = new(true, "Stopped"), ProcessExists = true } })
            Assert.Throws<LifecycleException>(() => backups.Create("Recovery", "synthetic", state));
        Assert.False(Directory.Exists(f.Data));
    }
    [Fact] public void ConfigOnlyBackupDoesNotTouchLockedDatabase()
    {
        using var f = new Fixture(); using var held = new FileStream(Path.Combine(f.Install, "ipban.sqlite"), FileMode.Open, FileAccess.ReadWrite, FileShare.None);
        var result = new BackupService(f.Install, f.Data).Create("Config", "synthetic", new() { Service = new(true, "Running"), ProcessExists = true });
        Assert.DoesNotContain(result.Manifest.Files, x => x.Name.StartsWith("ipban.sqlite", StringComparison.Ordinal)); BackupService.Verify(result);
    }
    [Fact] public void LateBackupLockCreatesNoPartialBackupOrSourceMutation()
    {
        using var f = new Fixture(); string db = Path.Combine(f.Install, "ipban.sqlite"); var original = File.ReadAllBytes(db);
        using (var held = new FileStream(db, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
            Assert.Throws<LifecycleException>(() => new BackupService(f.Install, f.Data).Create("Recovery", "synthetic", new() { Service = new(true, "Stopped") }));
        Assert.False(Directory.Exists(f.Data)); Assert.Equal(original, File.ReadAllBytes(db));
    }
    [Fact] public void OfflineBackupKeepsWalAndRollbackJournalTogether()
    {
        using var f = new Fixture(); foreach (string name in new[] { "ipban.sqlite-wal", "ipban.sqlite-journal" }) File.WriteAllText(Path.Combine(f.Install, name), "synthetic " + name);
        var backup = new BackupService(f.Install, f.Data).Create("Recovery", "synthetic", new() { Service = new(true, "Stopped") });
        Assert.Contains(backup.Manifest.Files, x => x.Name == "ipban.sqlite-wal"); Assert.Contains(backup.Manifest.Files, x => x.Name == "ipban.sqlite-journal"); BackupService.Verify(backup);
    }

    private sealed class WorkflowHost(Fixture fixture) : IRecoveryHost, IRemovalHost
    {
        public List<string> Steps = [];
        public string FailAt = "";
        public bool stopped;
        public Task<Snapshot> DiagnoseAsync() => Task.FromResult(ContractTests.Healthy with { ProcessExists = !stopped, Service = new(true, stopped ? "Stopped" : "Running") });
        public Task InspectFirewallAsync() => Step("inspect");
        public async Task StopAsync(bool allowKill) { await Step("stop"); stopped = true; await InstallationFiles.WaitReleasedAsync(fixture.Install, TimeSpan.FromMilliseconds(30)); }
        public async Task<BackupResult> BackupAsync(string operation) { await Step("backup"); return new BackupService(fixture.Install, fixture.Data).Create("Recovery", operation, await DiagnoseAsync()); }
        public Task RegisterAsync() => Step("register");
        public Task DeleteRegistrationAsync() => Step("delete");
        public Task RemoveFirewallAsync() => Step("firewall");
        public async Task<string?> RetainDirectoryAsync() { await Step("retain"); Directory.Move(fixture.Install, fixture.Install + ".BROKEN"); return fixture.Install + ".BROKEN"; }
        public async Task RestoreRetainedDirectoryAsync(string retained) { await Step("rollback"); Directory.Move(retained, fixture.Install); }
        public Task InstallLatestAsync() => Step("install");
        public Task RestoreAsync(BackupResult backup, bool allowMalformedSkip) => Step("restore");
        public Task ApplyPolicyAsync() => Step("policy");
        public Task StartAsync() => Step("start");
        public Task<OperationResult> VerifyRecoveryAsync(bool policy, string[] whitelist, string[] blacklist) => Task.FromResult(new OperationResult(true, "synthetic"));
        public Task<bool> VerifyAbsentAsync() => Task.FromResult(true);
        private Task Step(string step) { Steps.Add(step); if (step == FailAt) throw new IOException("synthetic " + step); return Task.CompletedTask; }
    }
    [Theory]
    [InlineData("remove")][InlineData("force")][InlineData("over")][InlineData("repair")]
    public async Task EveryWorkflowBlocksBeforeBackupAndMutationWhenResourceLocked(string operation)
    {
        using var f = new Fixture(); var h = new WorkflowHost(f); string db = Path.Combine(f.Install, "ipban.sqlite");
        using (var held = new FileStream(db, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
            await Assert.ThrowsAsync<LifecycleException>(() => Run(h, operation));
        Assert.Contains("stop", h.Steps); Assert.DoesNotContain("backup", h.Steps); Assert.DoesNotContain("delete", h.Steps);
        Assert.DoesNotContain("firewall", h.Steps); Assert.DoesNotContain("retain", h.Steps); Assert.DoesNotContain("install", h.Steps);
        Assert.Equal("synthetic database bytes", File.ReadAllText(db)); Assert.False(Directory.Exists(f.Data));
    }
    [Theory][InlineData("remove")][InlineData("force")]
    public async Task RegistrationFailureRollsBackOnlyAtomicRenameAndKeepsBackup(string operation)
    {
        using var f = new Fixture(); var h = new WorkflowHost(f) { FailAt = "delete" };
        await Assert.ThrowsAsync<IOException>(() => Run(h, operation));
        Assert.Equal("rollback", h.Steps.Last()); Assert.True(File.Exists(Path.Combine(f.Install, "ipban.sqlite")));
        Assert.Single(Directory.GetFiles(f.Data, "manifest.json", SearchOption.AllDirectories)); Assert.DoesNotContain("install", h.Steps);
    }
    private static Task<OperationResult> Run(WorkflowHost host, string operation) => operation == "remove" ? RemovalWorkflow.RunAsync(host, true) :
        RecoveryWorkflow.RunAsync(host, operation switch { "force" => RecoveryMode.ForceReinstall, "over" => RecoveryMode.ReinstallOver, _ => RecoveryMode.Repair }, true);

    [Fact] public async Task ForceInstallerFailureKeepsRetainedTreeAndNeverStarts()
    {
        using var f = new Fixture(); var host = new WorkflowHost(f) { FailAt = "install" };
        var error = await Assert.ThrowsAsync<IOException>(() => Run(host, "force"));
        Assert.True(File.Exists(Path.Combine(f.Install + ".BROKEN", "ipban.sqlite")));
        Assert.DoesNotContain("start", host.Steps); Assert.DoesNotContain("rollback", host.Steps);
        Assert.Contains("Backup preserved", error.Message);
    }
    [Theory][InlineData(true)][InlineData(false)]
    public void FailedRestoreNeverTruncatesPriorSqlite(bool locked)
    {
        using var f = new Fixture(); string target = Path.Combine(f.Install, "ipban.sqlite"), source = Path.Combine(f.Root, "backup.sqlite");
        File.WriteAllText(source, "replacement synthetic bytes"); byte[] before = File.ReadAllBytes(target);
        using (var held = locked ? new FileStream(target, FileMode.Open, FileAccess.ReadWrite, FileShare.None) : null)
            Assert.Throws<LifecycleException>(() => RecoveryFileRestore.WriteVerified(source, target, locked ? BackupService.Hash(source) : new string('0', 64)));
        Assert.Equal(before, File.ReadAllBytes(target)); Assert.Empty(Directory.GetFiles(f.Install, "*.tmp"));
    }
    [Fact] public void VerifiedRestoreAtomicallyReplacesCompleteFile()
    {
        using var f = new Fixture(); string source = Path.Combine(f.Root, "backup.sqlite"), target = Path.Combine(f.Install, "ipban.sqlite");
        File.WriteAllText(source, "replacement synthetic bytes"); RecoveryFileRestore.WriteVerified(source, target, BackupService.Hash(source));
        Assert.Equal(File.ReadAllBytes(source), File.ReadAllBytes(target)); Assert.Empty(Directory.GetFiles(f.Install, "*.tmp"));
    }
}
