using EXPC.IPBanManager.Core;
using EXPC.IPBanManager.Infrastructure.Windows;
using EXPC.IPBanManager.App;
using System.Diagnostics;
using Xunit;

namespace EXPC.IPBanManager.Tests;

public class ProtectionVerificationTests
{
    private static Snapshot Healthy => ContractTests.Healthy with { ProcessExists = true, ProcessIdentityValid = true,
        Whitelist = [], Firewall = new(true, false, true, [], [], true) };
    [Fact] public void CleanInstallActiveProfileEnabledBlockWithNoTrustedListPasses()
    { Assert.Empty(ProtectionVerification.Failures(Healthy, true, [])); Assert.Equal("READY", Healthy.Overall); Assert.False(Healthy.Protected); }
    [Fact] public void EmptyWhitelistDoesNotRequireAnAllowRule()
    {
        Assert.Empty(ProtectionVerification.Failures(Healthy, true, []));
        var populated = Healthy with { Whitelist = ["192.0.2.10"] };
        Assert.Contains("TRUSTED_FIREWALL", ProtectionVerification.Failures(populated, true, populated.Whitelist));
        Assert.False(populated.Protected);
    }
    [Theory][InlineData(false)][InlineData(true)]
    public void DisabledBlockRuleNeverReportsProtectedEvenWithAnotherEnabledRule(bool anotherEnabled)
    {
        var state = Healthy with { Firewall = Healthy.Firewall with { BlockRule = anotherEnabled, BlockRuleDisabled = true, InventoryBlocked = ["203.0.113.40"] } };
        Assert.Contains("BLOCK_DISABLED", ProtectionVerification.Failures(state, true, [])); Assert.False(state.Protected);
        Assert.Equal(StatusTone.Warning, StatusPresentation.BlockRule(state).Tone);
    }
    [Theory]
    [InlineData("SERVICE")][InlineData("PROFILE")][InlineData("FIREWALL_READ")][InlineData("FIREWALL_DISABLED")]
    [InlineData("PROCESS_IDENTITY")][InlineData("BLOCK_MISSING")][InlineData("INSTALLATION")]
    public void EachCriticalProtectionFailureRemainsAFailure(string code)
    {
        var state = code switch
        {
            "SERVICE" => Healthy with { Service = Healthy.Service with { State = "Stopped" } },
            "PROFILE" => Healthy with { PolicyValid = false },
            "FIREWALL_READ" => Healthy with { Firewall = Healthy.Firewall with { Readable = false } },
            "FIREWALL_DISABLED" => Healthy with { Firewall = Healthy.Firewall with { Enabled = false } },
            "PROCESS_IDENTITY" => Healthy with { ProcessIdentityValid = false },
            "BLOCK_MISSING" => Healthy with { Blacklist = ["203.0.113.40"], Firewall = Healthy.Firewall with { BlockRule = false } },
            _ => Healthy with { Error = "Synthetic critical probe failure" }
        };
        Assert.Contains(code, ProtectionVerification.Failures(state, true, [])); Assert.False(state.Protected);
    }
    [Fact] public void MissingProcessOrInvalidServiceIdentityFails()
    {
        Assert.False((Healthy with { ProcessExists = false }).Protected);
        Assert.False((Healthy with { Service = Healthy.Service with { IdentityValid = false } }).Protected);
    }
    [Fact] public void ExistingTrustedCoverageAndDelayedStartupChecksArePreserved()
    {
        Assert.Contains("TRUSTED_CONFIG", ProtectionVerification.Failures(Healthy, true, ["192.0.2.10"]));
        Assert.Contains("STARTUP", ProtectionVerification.Failures(Healthy with { Service = Healthy.Service with { Startup = "Manual" } }, true, []));
        var covered = Healthy with { Whitelist = ["192.0.2.10"], Firewall = Healthy.Firewall with { WhitelistRule = true, Whitelist = ["192.0.2.10"] } };
        Assert.Empty(ProtectionVerification.Failures(covered, true, covered.Whitelist));
    }
    [Fact] public void ProcessIdentityProbeReadsOnlyExactImageForPositivePid()
    {
        using var process = Process.GetCurrentProcess();
        Assert.True(RunningProcessIdentity.Matches(process.Id, process.MainModule!.FileName));
        Assert.False(RunningProcessIdentity.Matches(process.Id, Path.Combine(AppContext.BaseDirectory, "unrelated.exe")));
        Assert.False(RunningProcessIdentity.Matches(0, process.MainModule.FileName));
    }
    [Theory][InlineData(true)][InlineData(false)]
    public async Task FullProfileTransactionWithEmptyTrustedListUsesOperationPredicate(bool enabledBlock)
    {
        var root = new DirectoryInfo(AppContext.BaseDirectory);
        while (root != null && !File.Exists(Path.Combine(root.FullName, "EXPC-IPBan.sln"))) root = root.Parent;
        string directory = Path.Combine(root!.FullName, "artifacts", "test-fixtures", "empty-trusted-profile-" + Guid.NewGuid().ToString("N"));
        string install = Path.Combine(directory, "install"), data = Path.Combine(directory, "data");
        Directory.CreateDirectory(install);
        string config = Path.Combine(install, "ipban.config");
        File.WriteAllText(config, "<configuration><appSettings><add key='Whitelist' value=''/></appSettings></configuration>");
        bool running = true; var stages = new List<string>();
        Snapshot Read() => Healthy with
        {
            PolicyValid = ConfigDocument.Parse(File.ReadAllText(config)).HasPolicy,
            Service = Healthy.Service with { State = running ? "Running" : "Stopped" },
            ProcessExists = running, ProcessIdentityValid = running,
            Firewall = Healthy.Firewall with { BlockRule = enabledBlock, BlockRuleDisabled = !enabledBlock }
        };
        var workflow = new ProfileApplication(() => Task.FromResult(Read()),
            () => { running = false; stages.Add("stop"); return Task.CompletedTask; },
            () => { running = true; stages.Add("start"); return Task.CompletedTask; },
            whitelist =>
            {
                stages.Add("verify"); Assert.Empty(whitelist);
                var failures = ProtectionVerification.OperationFailures(Read(), true, whitelist);
                return Task.FromResult(new OperationResult(failures.Length == 0, string.Join(',', failures)));
            }, (_, _) => { }, install, data);
        var result = await workflow.RunAsync();
        Assert.True(result.Success); Assert.Equal(new[] { "stop", "start", "verify" }, stages);
        Assert.True(ConfigDocument.Parse(File.ReadAllText(config)).HasPolicy);
        Assert.Empty(ConfigDocument.Parse(File.ReadAllText(config)).Entries("Whitelist"));
    }
}
