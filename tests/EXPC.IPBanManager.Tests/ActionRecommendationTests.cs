using EXPC.IPBanManager.App;
using EXPC.IPBanManager.Core;
using Xunit;

namespace EXPC.IPBanManager.Tests;

public sealed class ActionRecommendationTests
{
    private static Snapshot Healthy => ContractTests.Healthy with
    {
        Whitelist = ["192.0.2.10"],
        ProcessExists = true, ProcessIdentityValid = true,
        Firewall = new(true, true, true, ["192.0.2.10"], [], true)
    };

    [Fact]
    public void HealthyRecoveryIsNotRequiredButManualReinstallsAreAvailable()
    {
        var advice = RecoveryPresentation.Describe(Healthy);
        Assert.Equal(StatusTone.Pass, advice.Summary.Tone);
        Assert.Contains("не требуется", advice.Summary.Text);
        Assert.Empty(advice.RecommendationAction);
        Assert.False(advice.Options.Single(x => x.Action == "repair").Enabled);
        Assert.Contains("Не требуется", advice.Options.Single(x => x.Action == "repair").Reason);
        Assert.True(advice.Options.Single(x => x.Action == "reinstall").Enabled);
        Assert.True(advice.Options.Single(x => x.Action == "force").Enabled);
        Assert.True(advice.Options.Single(x => x.Action == "force").Danger);
    }

    [Fact]
    public void AbsentInstallationDoesNotLookLikeBrokenRecovery()
    {
        var advice = RecoveryPresentation.Describe(new());
        Assert.Equal(StatusTone.Neutral, advice.Summary.Tone);
        Assert.Empty(advice.RecommendationAction);
        Assert.Contains("Установить", advice.RecommendationLabel);
        Assert.False(advice.Options.Single(x => x.Action == "repair").Enabled);
    }

    [Fact]
    public void OrphanValidFilesRecommendRepair()
    {
        var advice = RecoveryPresentation.Describe(Healthy with { Service = new() });
        Assert.Contains("ORPHAN_FILES", advice.Summary.Text);
        Assert.Equal("repair", advice.RecommendationAction);
        Assert.True(advice.Options.Single(x => x.Action == "repair").Enabled);
    }

    [Fact]
    public void MissingOrInvalidExecutableRequiresReinstall()
    {
        foreach (var state in new[] { Healthy with { Executable = false, ExecutableValid = false }, Healthy with { ExecutableValid = false } })
        {
            var advice = RecoveryPresentation.Describe(state);
            Assert.Equal("reinstall", advice.RecommendationAction);
            Assert.False(advice.Options.Single(x => x.Action == "repair").Enabled);
        }
    }

    [Fact]
    public void MalformedConfigOnlyOffersForceReinstall()
    {
        var advice = RecoveryPresentation.Describe(Healthy with { ConfigValid = false });
        Assert.Equal("force", advice.RecommendationAction);
        Assert.False(advice.Options.Single(x => x.Action == "reinstall").Enabled);
        Assert.Contains("Повреждённый XML", advice.Options.Single(x => x.Action == "reinstall").Reason);
        Assert.False(advice.Options.Single(x => x.Action == "repair").Enabled);
    }

    [Fact]
    public void HungServiceDoesNotRecommendRepairWhichCannotTerminateHungProcess()
    {
        var advice = RecoveryPresentation.Describe(Healthy with { Hung = true });
        Assert.Equal("reinstall", advice.RecommendationAction);
        Assert.False(advice.Options.Single(x => x.Action == "repair").Enabled);
        Assert.Contains("Зависшая", advice.Options.Single(x => x.Action == "repair").Reason);
    }

    [Fact]
    public void UnknownInstallerRebootAndIdentityMismatchBlockEveryRecoveryWithReason()
    {
        foreach (var state in new[]
        {
            Healthy with { Error = "Fixture probe failure" },
            Healthy with { InstallerActive = true },
            Healthy with { PendingReboot = true },
            Healthy with { Service = Healthy.Service with { IdentityValid = false } }
        })
        {
            var advice = RecoveryPresentation.Describe(state);
            Assert.Equal(StatusTone.Warning, advice.Summary.Tone);
            Assert.Empty(advice.RecommendationAction);
            Assert.NotEmpty(advice.RecommendationReason);
            Assert.All(advice.Options, option => { Assert.False(option.Enabled); Assert.NotEmpty(option.Reason); });
            Assert.Equal("check", DashboardPresentation.NextAction(state).Page);
        }
    }

    [Fact]
    public void EveryDisabledRecoveryOptionHasAnExplanation()
    {
        foreach (var state in new[] { Healthy, new Snapshot(), Healthy with { ConfigValid = false }, Healthy with { PendingReboot = true }, Healthy with { Hung = true } })
            Assert.All(RecoveryPresentation.Describe(state).Options.Where(x => !x.Enabled), option => Assert.False(string.IsNullOrWhiteSpace(option.Reason)));
    }

    [Fact]
    public async Task EnabledRecommendationsRespectActualBackendGuards()
    {
        foreach (var state in new[] { Healthy, new Snapshot(), Healthy with { Service = new() }, Healthy with { ConfigValid = false }, Healthy with { ExecutableValid = false }, Healthy with { Hung = true } })
        {
            foreach (var option in RecoveryPresentation.Describe(state).Options.Where(x => x.Enabled))
            {
                var mode = option.Action switch { "repair" => RecoveryMode.Repair, "reinstall" => RecoveryMode.ReinstallOver, _ => RecoveryMode.ForceReinstall };
                var host = new SyntheticRecoveryHost(state);
                var result = await RecoveryWorkflow.RunAsync(host, mode, true);
                Assert.True(result.Success);
                Assert.Equal("diagnose", host.Calls[0]);
                Assert.Equal("verify", host.Calls[^1]);
            }
        }
    }

    [Fact]
    public void DashboardProvidesOneStateDrivenNextAction()
    {
        Assert.Equal("install", DashboardPresentation.NextAction(new()).Page);
        Assert.Equal("recovery", DashboardPresentation.NextAction(Healthy with { ConfigValid = false }).Page);
        Assert.Equal("whitelist", DashboardPresentation.NextAction(Healthy with { Whitelist = [] }).Page);
        Assert.Equal("profile", DashboardPresentation.NextAction(Healthy with { PolicyValid = false }).Page);
        Assert.Equal("service", DashboardPresentation.NextAction(Healthy with { Service = new(true, "Stopped") }).Page);
        Assert.Equal("check", DashboardPresentation.NextAction(Healthy).Page);
        Assert.Contains("не требуется", DashboardPresentation.NextAction(Healthy).Reason);
    }

    [Fact]
    public void ExistingPrivatePresetChangesNextWhitelistAction()
    {
        var state = Healthy with { Whitelist = [] };
        Assert.Equal("Применить мой список", DashboardPresentation.NextAction(state, 3).Label);
        Assert.Equal("Добавить trusted IP", DashboardPresentation.NextAction(state).Label);
    }

    [Fact]
    public void FirewallOrTransitionProblemsLeadToDiagnosticsNotUnrelatedMutations()
    {
        Assert.Equal("check", DashboardPresentation.NextAction(Healthy with { Firewall = Healthy.Firewall with { Enabled = false } }).Page);
        Assert.Equal("check", DashboardPresentation.NextAction(Healthy with { Firewall = Healthy.Firewall with { Readable = false } }).Page);
        Assert.Equal("check", DashboardPresentation.NextAction(Healthy with { Firewall = Healthy.Firewall with { Error = "Fixture" } }).Page);
        Assert.Equal("check", DashboardPresentation.NextAction(Healthy with { Service = new(true, "StartPending") }).Page);
    }

    private sealed class SyntheticRecoveryHost(Snapshot state) : IRecoveryHost
    {
        public List<string> Calls { get; } = [];
        private Task Note(string step) { Calls.Add(step); return Task.CompletedTask; }
        public async Task<Snapshot> DiagnoseAsync() { await Note("diagnose"); return state; }
        public async Task<BackupResult> BackupAsync(string operation) { await Note("backup"); return new("fixture", new(DateTimeOffset.UnixEpoch, "fixture", operation, "4.1.0", "Stopped", true, [])); }
        public Task StopAsync(bool allowKill) => Note("stop");
        public Task RestoreRetainedDirectoryAsync(string retained) => Note("rollback-retain");
        public Task RegisterAsync() => Note("register");
        public Task DeleteRegistrationAsync() => Note("delete-registration");
        public async Task<string?> RetainDirectoryAsync() { await Note("retain"); return "fixture"; }
        public Task InstallLatestAsync() => Note("install");
        public Task RestoreAsync(BackupResult backup, bool allowMalformedSkip) => Note("restore");
        public Task ApplyPolicyAsync() => Note("policy");
        public Task StartAsync() => Note("start");
        public async Task<OperationResult> VerifyRecoveryAsync(bool policy, string[] whitelist, string[] blacklist) { await Note("verify"); return new(true, "Fixture success"); }
    }
}
