using EXPC.IPBanManager.Core;
using Xunit;

namespace EXPC.IPBanManager.Tests;

public class RecoveryTests
{
    private sealed class Host : IRecoveryHost
    {
        public Snapshot State = ContractTests.Healthy;
        public List<string> Steps = [];
        public string? Failure;
        private Task Step(string name) { Steps.Add(name); if (Failure == name) throw new IOException(name); return Task.CompletedTask; }
        public async Task<Snapshot> DiagnoseAsync() { await Step("diagnose"); return State; }
        public async Task<BackupResult> BackupAsync(string operation) { await Step("backup"); return new("fixture", new(DateTimeOffset.UtcNow, "fixture", operation, "4.1.0", "Stopped", true, [])); }
        public Task StopAsync(bool allowKill) => Step(allowKill ? "stop-force" : "stop");
        public Task RegisterAsync() => Step("register");
        public Task DeleteRegistrationAsync() => Step("delete-registration");
        public async Task<string?> RetainDirectoryAsync() { await Step("retain"); return "IPBan.BROKEN_fixture"; }
        public Task RestoreRetainedDirectoryAsync(string retained) => Step("rollback-retain");
        public Task InstallLatestAsync() => Step("install");
        public Task RestoreAsync(BackupResult backup, bool allowMalformedSkip) => Step(allowMalformedSkip ? "restore-safe" : "restore");
        public Task ApplyPolicyAsync() => Step("policy");
        public Task StartAsync() => Step("start");
        public async Task<OperationResult> VerifyRecoveryAsync(bool policy, string[] whitelist, string[] blacklist) { await Step("verify"); return new(true, "verified"); }
    }
    [Fact]
    public async Task ForceOrderPreservesBeforeMutation()
    {
        var host = new Host(); var result = await RecoveryWorkflow.RunAsync(host, RecoveryMode.ForceReinstall, true);
        Assert.Equal(new[] { "diagnose", "stop-force", "backup", "retain", "delete-registration", "install", "restore-safe", "policy", "start", "verify" }, host.Steps); Assert.NotNull(result.RetainedDirectory);
    }
    [Fact] public async Task RepairDoesNotInstallOrReplaceConfig() { var h = new Host(); await RecoveryWorkflow.RunAsync(h, RecoveryMode.Repair, true); Assert.Equal(new[] { "diagnose", "stop", "backup", "register", "start", "verify" }, h.Steps); }
    [Fact] public async Task ReinstallPreservesWithoutSilentPolicyRepair() { var h = new Host(); await RecoveryWorkflow.RunAsync(h, RecoveryMode.ReinstallOver, true); Assert.Contains("restore", h.Steps); Assert.DoesNotContain("policy", h.Steps); Assert.DoesNotContain("retain", h.Steps); }
    [Theory]
    [InlineData("backup")]
    [InlineData("stop-force")]
    [InlineData("delete-registration")]
    [InlineData("retain")]
    public async Task FailureBlocksInstaller(string failure) { var h = new Host { Failure = failure }; await Assert.ThrowsAsync<IOException>(() => RecoveryWorkflow.RunAsync(h, RecoveryMode.ForceReinstall, true)); Assert.DoesNotContain("install", h.Steps); }
    [Fact] public async Task ConfirmationIsRequired() { var h = new Host(); await Assert.ThrowsAsync<InvalidOperationException>(() => RecoveryWorkflow.RunAsync(h, RecoveryMode.ForceReinstall, false)); Assert.Empty(h.Steps); }
    [Fact] public async Task PendingRebootBlocksMutations() { var h = new Host { State = ContractTests.Healthy with { PendingReboot = true } }; await Assert.ThrowsAsync<InvalidOperationException>(() => RecoveryWorkflow.RunAsync(h, RecoveryMode.ForceReinstall, true)); Assert.Equal(new[] { "diagnose" }, h.Steps); }
    [Theory][InlineData(true, false, false)][InlineData(false, true, false)][InlineData(false, false, true)]
    public async Task StrongOrInstallationTargetedRebootStillFailsClosedBeforeLifecycle(bool cbs, bool update, bool target)
    {
        var h = new Host { State = ContractTests.Healthy with { Reboot = new(cbs, update, 1, target) } };
        await Assert.ThrowsAsync<InvalidOperationException>(() => RecoveryWorkflow.RunAsync(h, RecoveryMode.ForceReinstall, true));
        Assert.Equal(new[] { "diagnose" }, h.Steps);
    }
    [Fact] public async Task AdvisoryPFROUsesTheExistingSyntheticRecoveryLifecycleWithoutGlobalRebootBlock()
    {
        var h = new Host { State = ContractTests.Healthy with { Reboot = new(false, false, 9) } };
        var result = await RecoveryWorkflow.RunAsync(h, RecoveryMode.Repair, true);
        Assert.True(result.Success); Assert.Equal(new[] { "diagnose", "stop", "backup", "register", "start", "verify" }, h.Steps);
    }
    [Fact] public async Task MalformedConfigBlocksOverButNotForce() { var h = new Host { State = ContractTests.Healthy with { ConfigValid = false } }; await Assert.ThrowsAsync<InvalidOperationException>(() => RecoveryWorkflow.RunAsync(h, RecoveryMode.ReinstallOver, true)); h.Steps.Clear(); await RecoveryWorkflow.RunAsync(h, RecoveryMode.ForceReinstall, true); Assert.Contains("restore-safe", h.Steps); }
    [Fact] public async Task UnknownBlocksAllRecovery() { foreach (var mode in Enum.GetValues<RecoveryMode>()) { var h = new Host { State = ContractTests.Healthy with { Error = "Unknown" } }; await Assert.ThrowsAsync<InvalidOperationException>(() => RecoveryWorkflow.RunAsync(h, mode, true)); Assert.Equal(new[] { "diagnose" }, h.Steps); } }
}
