using EXPC.IPBanManager.Core;
using Xunit;

namespace EXPC.IPBanManager.Tests;

public sealed class RemovalTests
{
    private sealed class Host : IRemovalHost
    {
        public Snapshot State = ContractTests.Healthy;
        public readonly List<string> Steps = [];
        public string Failure = "";
        public bool Verified = true;
        private Task Step(string value) { Steps.Add(value); if (value == Failure) throw new IOException(value); return Task.CompletedTask; }
        public async Task<Snapshot> DiagnoseAsync() { await Step("diagnose"); return State; }
        public Task InspectFirewallAsync() => Step("inspect-rules");
        public async Task<BackupResult> BackupAsync(string operation) { await Step(operation); return new("fixture", new(DateTimeOffset.UtcNow, "fixture", operation, "4.1.0", "Stopped", true, [])); }
        public Task StopAsync(bool allowKill) { Assert.False(allowKill); return Step("stop-confirmed"); }
        public Task DeleteRegistrationAsync() => Step("delete-service");
        public Task RemoveFirewallAsync() => Step("remove-owned-rules");
        public async Task<string?> RetainDirectoryAsync() { await Step("retain-folder"); return "IPBan.BROKEN_fixture"; }
        public Task RestoreRetainedDirectoryAsync(string retained) => Step("rollback-retain");
        public async Task<bool> VerifyAbsentAsync() { await Step("verify-absent"); return Verified; }
    }
    [Fact]
    public async Task FullRemovalRequiresConfirmation()
    {
        var host = new Host(); await Assert.ThrowsAsync<InvalidOperationException>(() => RemovalWorkflow.RunAsync(host, false)); Assert.Empty(host.Steps);
    }
    [Fact]
    public async Task FullRemovalStopsAndReleasesBeforeBackupAndNeverInstalls()
    {
        var host = new Host(); var result = await RemovalWorkflow.RunAsync(host, true);
        Assert.True(result.Success); Assert.Equal("IPBan.BROKEN_fixture", result.RetainedDirectory);
        Assert.Equal(new[] { "diagnose", "inspect-rules", "stop-confirmed", "FullRemoval-Quiescent", "retain-folder", "delete-service", "remove-owned-rules", "verify-absent" }, host.Steps);
    }
    [Theory]
    [InlineData("inspect-rules")][InlineData("stop-confirmed")]
    [InlineData("FullRemoval-Quiescent")][InlineData("delete-service")][InlineData("remove-owned-rules")][InlineData("retain-folder")]
    public async Task FailureStopsAtExactFailedStage(string stage)
    {
        var host = new Host { Failure = stage }; await Assert.ThrowsAsync<IOException>(() => RemovalWorkflow.RunAsync(host, true));
        Assert.Equal(stage is "delete-service" or "remove-owned-rules" ? "rollback-retain" : stage, host.Steps.Last());
    }
    [Fact]
    public async Task RebootBlocksRemovalBeforeMutations()
    {
        var host = new Host { State = ContractTests.Healthy with { PendingReboot = true } }; await Assert.ThrowsAsync<InvalidOperationException>(() => RemovalWorkflow.RunAsync(host, true)); Assert.Equal(new[] { "diagnose" }, host.Steps);
    }
    [Theory][InlineData(true, false, false)][InlineData(false, true, false)][InlineData(false, false, true)]
    public async Task StructuredRebootEvidencePreservesRemovalFailClosed(bool cbs, bool update, bool target)
    {
        var host = new Host { State = ContractTests.Healthy with { Reboot = new(cbs, update, 1, target) } };
        await Assert.ThrowsAsync<InvalidOperationException>(() => RemovalWorkflow.RunAsync(host, true));
        Assert.Equal(new[] { "diagnose" }, host.Steps);
    }
    [Fact]
    public async Task UnverifiedAbsenceCannotPass()
    {
        var result = await RemovalWorkflow.RunAsync(new Host { Verified = false }, true); Assert.False(result.Success); Assert.NotNull(result.RetainedDirectory);
    }
    [Theory]
    [InlineData("identity")][InlineData("installer")][InlineData("probe")][InlineData("unknown")]
    public async Task UncertainPreflightNeverMutates(string reason)
    {
        var healthy = ContractTests.Healthy;
        var host = new Host { State = reason switch
        {
            "identity" => healthy with { Service = healthy.Service with { IdentityValid = false } },
            "installer" => healthy with { InstallerActive = true },
            "unknown" => new Snapshot { ProcessExists = true },
            _ => healthy with { Error = "synthetic probe error" }
        } };
        await Assert.ThrowsAsync<InvalidOperationException>(() => RemovalWorkflow.RunAsync(host, true));
        Assert.Equal(new[] { "diagnose" }, host.Steps);
    }
}
