using EXPC.IPBanManager.Core;
using EXPC.IPBanManager.Infrastructure.Windows;
using Xunit;

namespace EXPC.IPBanManager.Tests;

public class TrustedPresetApplicationTests
{
    private sealed class Fixture
    {
        public const string Original = "<configuration><!--keep--><appSettings><add key='Whitelist' value='192.0.2.10,192.0.2.10,198.51.100.0/24,203.0.113.10-203.0.113.20'/><add key='Blacklist' value='203.0.113.30'/><add key='Custom' value='keep'/><add key='FailedLoginAttemptsBeforeBan' value='9'/></appSettings><extra value='keep'/></configuration>";
        public string Install { get; }
        public string Data { get; }
        public string Config => Path.Combine(Install, "ipban.config");
        public string Override => Path.Combine(Install, "ipban.override.config");
        public string SavedConfig => Directory.GetFiles(Data, "ipban.config", SearchOption.AllDirectories).Single();
        public string State = "Running";
        public bool ProcessExists = true, FailStop, FailStart, StopPending, FailVerify, IdentityValid = true;
        public Action? AfterStop, OnVerify;
        public Action<string, string>? Replace;
        public List<string> Steps = [];
        public List<(string Level, string Message)> Logs = [];
        public string[] VerifiedWhitelist = [];

        public Fixture(string state = "Running")
        {
            var root = new DirectoryInfo(AppContext.BaseDirectory);
            while (root != null && !File.Exists(Path.Combine(root.FullName, "EXPC-IPBan.sln"))) root = root.Parent;
            Assert.NotNull(root);
            string directory = Path.Combine(root.FullName, "artifacts", "test-fixtures", "preset-apply-" + Guid.NewGuid().ToString("N"));
            Install = Path.Combine(directory, "install"); Data = Path.Combine(directory, "data");
            Directory.CreateDirectory(Install); File.WriteAllText(Config, Original);
            File.WriteAllText(Path.Combine(Install, "ipban.sqlite"), "synthetic database");
            State = state; ProcessExists = state == "Running";
        }

        private Task<Snapshot> Read() => Task.FromResult(ContractTests.Healthy with
        {
            Service = new(true, State, IdentityValid: IdentityValid), ProcessExists = ProcessExists,
            Whitelist = ConfigDocument.Parse(File.ReadAllText(Config)).Entries("Whitelist")
        });

        private Task Stop()
        {
            Assert.Equal(Original, File.ReadAllText(SavedConfig)); Steps.Add("stop");
            if (FailStop) throw new TimeoutException("synthetic stop timeout");
            State = StopPending ? "StopPending" : "Stopped"; ProcessExists = StopPending;
            if (!StopPending) Steps.Add("stopped");
            AfterStop?.Invoke(); return Task.CompletedTask;
        }

        private Task Start()
        {
            Steps.Add("start"); Assert.Equal("Stopped", State); Assert.False(ProcessExists);
            _ = ConfigDocument.Parse(File.ReadAllText(Config));
            if (FailStart) throw new TimeoutException("synthetic start timeout");
            State = "Running"; ProcessExists = true; Steps.Add("running"); return Task.CompletedTask;
        }

        private Task<OperationResult> Verify(string[] expected)
        {
            Steps.Add("verify"); Assert.Equal("Running", State);
            VerifiedWhitelist = expected;
            Assert.Equal(expected, ConfigDocument.Parse(File.ReadAllText(Config)).Entries("Whitelist"));
            OnVerify?.Invoke();
            return Task.FromResult(new OperationResult(!FailVerify, FailVerify ? "synthetic verify failure" : "verified"));
        }

        public Task<OperationResult> Run(string[] addresses, string? remove = null) => new ProfileApplication(Read, Stop, Start, Verify, (level, message) =>
        {
            Logs.Add((level, message));
            if (message.StartsWith("Whitelist backup verified:")) Steps.Add("backup");
            if (message.StartsWith("Whitelist: written config")) Steps.Add("validate");
        }, Install, Data, (source, target) =>
        {
            Steps.Add("write"); Assert.Equal("Stopped", State); Assert.False(ProcessExists);
            if (Replace != null) Replace(source, target); else File.Replace(source, target, null);
        }).RunWhitelistAsync(addresses, remove);

        public void AssertNoRestart(OperationResult result)
        {
            Assert.False(result.Success); Assert.StartsWith("ERROR:", result.Message);
            Assert.Contains(Logs, entry => entry.Level == "ERROR"); Assert.DoesNotContain("start", Steps);
            Assert.Empty(Directory.GetFiles(Install, "*.tmp"));
        }
    }

    [Theory]
    [InlineData("Running")]
    [InlineData("Stopped")]
    public async Task MergesWithoutDeletingExistingEntriesAndUsesConfirmedLifecycle(string initial)
    {
        var f = new Fixture(initial); var result = await f.Run(["198.51.100.20", "192.0.2.10", "198.51.100.20"]);
        Assert.True(result.Success);
        Assert.Equal(["backup", "stop", "stopped", "write", "validate", "start", "running", "verify"], f.Steps);
        var config = ConfigDocument.Parse(File.ReadAllText(f.Config));
        Assert.Equal(["192.0.2.10", "198.51.100.0/24", "203.0.113.10-203.0.113.20", "198.51.100.20"], config.Entries("Whitelist"));
        Assert.Equal(config.Entries("Whitelist"), f.VerifiedWhitelist);
        Assert.Equal(1, config.Get("Whitelist")!.Split(',').Count(entry => entry == "192.0.2.10"));
        Assert.Equal("9", config.Get("FailedLoginAttemptsBeforeBan")); Assert.False(config.HasPolicy);
        Assert.Equal("203.0.113.30", config.Get("Blacklist")); Assert.Equal("keep", config.Get("Custom"));
        Assert.Contains("<!--keep-->", File.ReadAllText(f.Config));
        Assert.Equal(Fixture.Original, File.ReadAllText(f.SavedConfig));
        Assert.DoesNotContain(f.Logs, entry => entry.Message.Contains("192.0.2.") || entry.Message.Contains("198.51.100.") || entry.Message.Contains("203.0.113."));
    }

    [Fact]
    public async Task SavedPrivatePresetFlowsIntoOperationalMergeWithoutChangingPreset()
    {
        var f = new Fixture();
        var preset = new TrustedPresetStore(Path.Combine(f.Data, "trusted-ips.local.json"));
        Assert.True(preset.Add("198.51.100.20"));
        string presetHash = BackupService.Hash(preset.FilePath);
        Assert.True((await f.Run(preset.Load())).Success);
        Assert.Contains("198.51.100.20", ConfigDocument.Parse(File.ReadAllText(f.Config)).Entries("Whitelist"));
        Assert.Equal(presetHash, BackupService.Hash(preset.FilePath));
    }

    [Fact]
    public async Task DirectRemoveOnlyRemovesExplicitSelectionAndPreservesOthers()
    {
        var f = new Fixture(); Assert.True((await f.Run([], "192.0.2.10")).Success);
        Assert.Equal(["198.51.100.0/24", "203.0.113.10-203.0.113.20"], f.VerifiedWhitelist);
        Assert.Equal("203.0.113.30", ConfigDocument.Parse(File.ReadAllText(f.Config)).Get("Blacklist"));
    }

    [Fact]
    public async Task NativeWhitelistRangeCanBeRemovedOnlyWhenExplicitlyRequested()
    {
        var f = new Fixture(); Assert.True((await f.Run([], "198.51.100.0/24")).Success);
        Assert.Equal(["192.0.2.10", "203.0.113.10-203.0.113.20"], f.VerifiedWhitelist);
    }

    [Fact]
    public async Task InvalidPresetFailsBeforeBackupOrServiceCalls()
    {
        var f = new Fixture();
        await Assert.ThrowsAsync<ArgumentException>(() => f.Run(["192.0.2.0/24"]));
        Assert.Empty(f.Steps); Assert.False(Directory.Exists(f.Data));
        Assert.Equal(Fixture.Original, File.ReadAllText(f.Config));
    }

    [Fact]
    public async Task WhitelistOverrideBlocksBeforeBackupOrStop()
    {
        var f = new Fixture();
        File.WriteAllText(f.Override, "<configuration><appSettings><add key='Whitelist' value='198.51.100.20'/></appSettings></configuration>");
        var result = await f.Run(["203.0.113.30"]);
        f.AssertNoRestart(result); Assert.Empty(f.Steps);
        Assert.Equal(Fixture.Original, File.ReadAllText(f.Config));
    }

    [Fact]
    public async Task UnrelatedPolicyOverrideDoesNotBlockWhitelistOnlyEdit()
    {
        var f = new Fixture();
        File.WriteAllText(f.Override, "<configuration><appSettings><add key='BanTime' value='00:01:00'/></appSettings></configuration>");
        Assert.True((await f.Run(["198.51.100.20"])).Success);
        Assert.Contains("00:01:00", File.ReadAllText(f.Override));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task FailedOrPendingStopPreventsWrites(bool throws)
    {
        var f = new Fixture { FailStop = throws, StopPending = !throws };
        f.AssertNoRestart(await f.Run(["198.51.100.20"]));
        Assert.DoesNotContain("write", f.Steps); Assert.Equal(Fixture.Original, File.ReadAllText(f.Config));
    }

    [Fact]
    public async Task WriteFailureLeavesByteExactOriginalAndDoesNotStart()
    {
        var f = new Fixture { Replace = (_, _) => throw new IOException("synthetic") };
        var result = await f.Run(["198.51.100.20"]); f.AssertNoRestart(result);
        Assert.Equal("Stopped", f.State); Assert.Equal(Fixture.Original, File.ReadAllText(f.Config));
        Assert.Contains("Исходный config подтверждён", result.Message);
    }

    [Fact]
    public async Task PostReplaceFailureRestoresOnlyConfigAndNeverStarts()
    {
        var f = new Fixture();
        f.Replace = (source, target) =>
        {
            File.Replace(source, target, null);
            File.WriteAllText(Path.Combine(f.Install, "ipban.sqlite"), "changed synthetic database");
            throw new IOException("synthetic post-replace error");
        };
        var result = await f.Run(["198.51.100.20"]); f.AssertNoRestart(result);
        Assert.Equal(Fixture.Original, File.ReadAllText(f.Config)); Assert.Contains("восстановлен из backup", result.Message);
        Assert.Equal("changed synthetic database", File.ReadAllText(Path.Combine(f.Install, "ipban.sqlite")));
    }

    [Fact]
    public async Task OverrideAppearingDuringWriteForcesRollback()
    {
        var f = new Fixture();
        f.Replace = (source, target) =>
        {
            File.Replace(source, target, null);
            File.WriteAllText(f.Override, "<configuration><appSettings><add key='Whitelist' value='203.0.113.30'/></appSettings></configuration>");
        };
        var result = await f.Run(["198.51.100.20"]); f.AssertNoRestart(result);
        Assert.Equal(Fixture.Original, File.ReadAllText(f.Config)); Assert.Contains("восстановлен из backup", result.Message);
    }

    [Fact]
    public async Task ExternalEditBeforeWriteIsNeverOverwritten()
    {
        var f = new Fixture(); f.AfterStop = () => File.AppendAllText(f.Config, "<!--external-->");
        var result = await f.Run(["198.51.100.20"]); f.AssertNoRestart(result);
        Assert.DoesNotContain("write", f.Steps); Assert.EndsWith("<!--external-->", File.ReadAllText(f.Config));
        Assert.Contains("rollback НЕ подтверждён", result.Message);
    }

    [Fact]
    public async Task ExternalEditAfterWriteIsNeverOverwrittenByRollback()
    {
        var f = new Fixture(); f.Replace = (source, target) => { File.Replace(source, target, null); File.AppendAllText(target, "<!--external-->"); };
        var result = await f.Run(["198.51.100.20"]); f.AssertNoRestart(result);
        Assert.EndsWith("<!--external-->", File.ReadAllText(f.Config)); Assert.Contains("rollback НЕ подтверждён", result.Message);
    }

    [Fact]
    public async Task ExternalEditDuringFinalVerificationCannotReturnSuccess()
    {
        var f = new Fixture(); f.OnVerify = () => File.AppendAllText(f.Config, "<!--external-->");
        var result = await f.Run(["198.51.100.20"]);
        Assert.False(result.Success); Assert.Contains("итоговое состояние config НЕ подтверждено", result.Message);
        Assert.Equal("Running", f.State); Assert.EndsWith("<!--external-->", File.ReadAllText(f.Config));
    }

    [Fact]
    public async Task FailedStartLeavesValidatedConfigAndReportsState()
    {
        var f = new Fixture { FailStart = true }; var result = await f.Run(["198.51.100.20"]);
        Assert.False(result.Success); Assert.DoesNotContain("verify", f.Steps);
        Assert.Contains("Config Whitelist записан и проверен", result.Message); Assert.Contains("Service=Stopped", result.Message);
    }

    [Fact]
    public async Task FailedFinalVerificationReportsErrorWithoutPretendingSuccess()
    {
        var f = new Fixture { FailVerify = true }; var result = await f.Run(["198.51.100.20"]);
        Assert.False(result.Success); Assert.Contains("Service=Running", result.Message);
        Assert.Contains(f.Logs, entry => entry.Level == "ERROR");
    }

    [Fact]
    public async Task ProcessRemainingAfterStopBlocksWriting()
    {
        var f = new Fixture(); f.AfterStop = () => f.ProcessExists = true;
        f.AssertNoRestart(await f.Run(["198.51.100.20"])); Assert.DoesNotContain("write", f.Steps);
    }
}
