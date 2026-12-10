using EXPC.IPBanManager.Core;
using EXPC.IPBanManager.App;
using Xunit;

namespace EXPC.IPBanManager.Tests;

[Collection("Language")]
public class RecoveryResultTests
{
    private static Snapshot Healthy => ContractTests.Healthy with { ProcessExists = true, ProcessIdentityValid = true,
        Blacklist = ["203.0.113.40", "198.51.100.20"], Firewall = new(true, false, false, [], [], true) {
            PermanentBlacklistRule = true, PermanentBlocked = ["203.0.113.40", "198.51.100.20"] } };

    private sealed class Host(Snapshot state) : IRecoveryHost
    {
        public Snapshot Before = state, After = state;
        public string? Failure;
        public List<string> Steps = [];
        private Task Step(string step) { Steps.Add(step); if (Failure == step) throw new IOException("Synthetic " + step); return Task.CompletedTask; }
        public Task<Snapshot> DiagnoseAsync() => Task.FromResult(Before);
        public async Task<BackupResult> BackupAsync(string operation) { await Step("backup"); return new("fixture", new(DateTimeOffset.UtcNow, "fixture", operation, "4.1.0", "Stopped", true, [])); }
        public Task StopAsync(bool allowKill) => Step("stop");
        public Task RegisterAsync() => Step("register");
        public Task DeleteRegistrationAsync() => Step("delete-registration");
        public async Task<string?> RetainDirectoryAsync() { await Step("retain"); return "fixture.BROKEN"; }
        public Task RestoreRetainedDirectoryAsync(string retained) => Step("rollback");
        public Task InstallLatestAsync() => Step("install");
        public Task RestoreAsync(BackupResult backup, bool allowMalformedSkip) => Step("restore");
        public Task ApplyPolicyAsync() => Step("policy");
        public Task StartAsync() => Step("start");
        public async Task<OperationResult> VerifyRecoveryAsync(bool policy, string[] whitelist, string[] blacklist)
        {
            await Step("verify-recovery");
            var failures = ProtectionVerification.RecoveryFailures(After, policy, whitelist, blacklist);
            return new(failures.Length == 0, string.Join(',', failures));
        }
    }

    [Theory]
    [InlineData(RecoveryMode.Repair, false)][InlineData(RecoveryMode.Repair, true)]
    [InlineData(RecoveryMode.ReinstallOver, false)][InlineData(RecoveryMode.ReinstallOver, true)]
    [InlineData(RecoveryMode.ForceReinstall, false)][InlineData(RecoveryMode.ForceReinstall, true)]
    public async Task LifecycleSuccessRemainsSuccessIndependentlyOfProtection(RecoveryMode mode, bool degraded)
    {
        var state = Healthy with { Firewall = Healthy.Firewall with { PermanentBlacklistRule = !degraded, PermanentBlocked = degraded ? [] : Healthy.Blacklist } };
        var host = new Host(state);
        var result = await RecoveryWorkflow.RunAsync(host, mode, true);
        Assert.True(result.Success); Assert.Equal("verify-recovery", host.Steps.Last());
        Assert.Equal(degraded ? "ATTENTION" : "PROTECTED", state.Overall);
        Assert.Equal(degraded ? EnforcementState.Degraded : EnforcementState.Enforced, ProtectionHealth.Enforcement(state).State);
        if (degraded) Assert.Contains("BLACKLIST_FIREWALL", ProtectionVerification.Failures(state, true, []));
        var ui = new UiActionState(); ui.TryBegin(new("maintenance", "reinstall", "Recovery"));
        ui.Complete(result.Success ? UiActionPhase.Success : UiActionPhase.Error, RecoveryPresentation.SuccessMessage("reinstall"));
        Assert.Equal(UiActionPhase.Success, ui.ForPage("maintenance").Phase);
    }

    [Theory][InlineData("stop")][InlineData("backup")][InlineData("install")][InlineData("restore")][InlineData("start")]
    public async Task LifecycleFailureIsNeverTurnedIntoSuccess(string stage)
    {
        var host = new Host(Healthy) { Failure = stage };
        await Assert.ThrowsAsync<IOException>(() => RecoveryWorkflow.RunAsync(host, RecoveryMode.ReinstallOver, true));
        Assert.DoesNotContain("verify-recovery", host.Steps);
    }

    [Theory][InlineData("SERVICE")][InlineData("PROCESS_IDENTITY")][InlineData("PROFILE")]
    [InlineData("INSTALLATION")][InlineData("STARTUP")][InlineData("TRUSTED_CONFIG")][InlineData("BLACKLIST_CONFIG")]
    public async Task RecoveryPostconditionFailureStillReturnsOperationError(string code)
    {
        var before = Healthy with { Whitelist = ["192.0.2.10"] };
        var after = code switch {
            "SERVICE" => before with { Service = before.Service with { State = "Stopped" } },
            "PROCESS_IDENTITY" => before with { ProcessIdentityValid = false },
            "PROFILE" => before with { PolicyValid = false },
            "INSTALLATION" => before with { ExecutableValid = false },
            "STARTUP" => before with { Service = before.Service with { Startup = "Manual" } },
            "TRUSTED_CONFIG" => before with { Whitelist = [] }, _ => before with { Blacklist = [] } };
        var result = await RecoveryWorkflow.RunAsync(new Host(before) { After = after }, RecoveryMode.ReinstallOver, true);
        Assert.False(result.Success); Assert.Contains(code, result.Message);
        var ui = new UiActionState(); ui.TryBegin(new("maintenance", "reinstall", "Recovery"));
        ui.Complete(result.Success ? UiActionPhase.Success : UiActionPhase.Error, result.Message);
        Assert.Equal(UiActionPhase.Error, ui.Current.Phase);
    }

    [Theory][InlineData("unreadable")][InlineData("disabled")][InlineData("scope")][InlineData("stale")][InlineData("allow-missing")]
    public void FirewallWarningsCannotBecomeRecoveryFailure(string fault)
    {
        var s = fault switch {
            "unreadable" => Healthy with { Firewall = Healthy.Firewall with { Readable = false } },
            "disabled" => Healthy with { Firewall = Healthy.Firewall with { Enabled = false } },
            "scope" => Healthy with { Firewall = Healthy.Firewall with { ScopeVerified = false } },
            "stale" => Healthy with { Firewall = Healthy.Firewall with { ObservedAt = DateTimeOffset.UtcNow.AddMinutes(-2) } },
            _ => Healthy with { Whitelist = ["192.0.2.10"] } };
        Assert.Empty(ProtectionVerification.RecoveryFailures(s, true, s.Whitelist, s.Blacklist));
        Assert.Equal("ATTENTION", s.Overall);
    }

    [Fact] public void PermanentBlocksWithoutRuleProduceExactMissingDeltaAndAttention()
    {
        var s = Healthy with { Firewall = Healthy.Firewall with { PermanentBlacklistRule = false, PermanentBlocked = [] } };
        var delta = BlockCoverage.Compare(s);
        Assert.Equal("ATTENTION", s.Overall); Assert.Equal(2, delta.ExpectedCount); Assert.Equal(0, delta.EffectiveCount);
        Assert.Equal(2, delta.MissingCount); Assert.Equal(Healthy.Blacklist.Order(), delta.Missing);
    }
    [Fact] public void DeltaUsesSetDifferenceAndKeepsTemporaryBansSeparate()
    {
        var now = DateTimeOffset.UtcNow;
        var s = Healthy with { Blacklist = ["203.0.113.40", "203.0.113.40"],
            CurrentBans = new() { ObservedAt = now, Decisions = [new("198.51.100.20", now.AddMinutes(-1), now.AddMinutes(1)), new("192.0.2.10", now.AddHours(-2), now.AddHours(-1))] },
            Firewall = Healthy.Firewall with { PermanentBlocked = ["203.0.113.40", "203.0.113.40", "192.0.2.20"] } };
        var permanent = BlockCoverage.Compare(s, now);
        Assert.Equal(1, permanent.ExpectedCount); Assert.Equal(2, permanent.EffectiveCount); Assert.Equal(0, permanent.MissingCount);
        var delta = BlockCoverage.Compare(s, FirewallCategory.DynamicBlocks, now);
        Assert.Equal(1, delta.ExpectedCount); Assert.Equal(0, delta.EffectiveCount); Assert.Equal(1, delta.MissingCount);
        Assert.Equal(["198.51.100.20"], delta.Missing ?? []);
    }
    [Theory][InlineData(false)][InlineData(true)]
    public void DisabledFirewallOrOnlyDisabledRuleHasNoEffectiveCoverage(bool firewallDisabled)
    {
        var s = Healthy with { Firewall = Healthy.Firewall with { Enabled = !firewallDisabled, PermanentBlacklistRule = firewallDisabled } };
        var delta = BlockCoverage.Compare(s);
        Assert.Equal(0, delta.EffectiveCount); Assert.Equal(2, delta.MissingCount); Assert.Equal("ATTENTION", s.Overall);
    }
    [Fact] public void UnknownFirewallDoesNotFabricateZeroOrMissingCounts()
    {
        var delta = BlockCoverage.Compare(Healthy with { Firewall = Healthy.Firewall with { Readable = false } });
        Assert.Equal(2, delta.ExpectedCount); Assert.Null(delta.EffectiveCount); Assert.Null(delta.MissingCount);
    }
    [Fact] public void RangesDoNotProduceFakeAddressCountsOrFalseMissingAddresses()
    {
        var delta = BlockCoverage.Compare(Healthy with { Firewall = Healthy.Firewall with { PermanentBlocked = ["203.0.113.0/24"] } });
        Assert.Equal(2, delta.ExpectedCount); Assert.Null(delta.EffectiveCount); Assert.Equal(1, delta.MissingCount);
        Assert.Equal(["198.51.100.20"], delta.Missing!);
        Assert.Equal("BLOCK_COUNT_UNAVAILABLE", delta.Reason);
    }
    [Theory][InlineData("ru")][InlineData("en")]
    public void HealthyInstallationDoesNotRecommendReinstallAndKeepsMessagesSeparate(string language)
    {
        try {
            L.SetLanguage(language); var advice = RecoveryPresentation.Describe(Healthy);
            Assert.Equal("", advice.RecommendationAction); Assert.False(advice.Options.Single(x => x.Action == "repair").Enabled);
            Assert.True(advice.Options.Single(x => x.Action == "reinstall").Enabled);
            Assert.StartsWith("✓", RecoveryPresentation.SuccessMessage("reinstall"));
            Assert.StartsWith("⚠", L.Get("RecoveryProtectionAttention"));
            Assert.DoesNotContain("verify.BLACKLIST_CONFIG", L.Message("PROTECTION_VERIFY_FAILED[BLACKLIST_CONFIG]"));
            Assert.Equal(L.Get("RecoveryVerifyFailed") + L.Get("verify.BLACKLIST_CONFIG"), L.Message("RECOVERY_VERIFY_FAILED[BLACKLIST_CONFIG]"));
        } finally { L.SetLanguage("ru"); }
    }
}
