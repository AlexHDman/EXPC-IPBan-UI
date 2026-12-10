using EXPC.IPBanManager.Core;
using EXPC.IPBanManager.Infrastructure.Windows;
using Xunit;

namespace EXPC.IPBanManager.Tests;

public class ProfileTests
{
    private sealed class Fixture
    {
        public const string Original = "<configuration><!--keep--><appSettings><add key='Whitelist' value='192.0.2.10'/><add key='Blacklist' value='203.0.113.0/24'/><add key='Custom' value='keep'/></appSettings><extra value='keep'/></configuration>";
        public string Install { get; }
        public string Data { get; }
        public string Config => Path.Combine(Install, "ipban.config");
        public string Override => Path.Combine(Install, "ipban.override.config");
        public string SavedConfig => Directory.GetFiles(Data, "ipban.config", SearchOption.AllDirectories).Single();
        public string ServiceState = "Running";
        public bool ProcessExists = true, IdentityValid = true, FailStop, StopPending, FailStart, StartPending, FailVerify;
        public Action? AfterStop;
        public Action<string, string>? Replace;
        public List<string> Steps = [];
        public List<(string Level, string Message)> Logs = [];

        public Fixture(string state = "Running")
        {
            var root = new DirectoryInfo(AppContext.BaseDirectory);
            while (root != null && !File.Exists(Path.Combine(root.FullName, "EXPC-IPBan.sln"))) root = root.Parent;
            Assert.NotNull(root);
            string directory = Path.Combine(root.FullName, "artifacts", "test-fixtures", "profile-" + Guid.NewGuid().ToString("N"));
            Install = Path.Combine(directory, "install"); Data = Path.Combine(directory, "data");
            Directory.CreateDirectory(Install); File.WriteAllText(Config, Original);
            File.WriteAllText(Path.Combine(Install, "ipban.sqlite"), "synthetic database must not be restored");
            ServiceState = state; ProcessExists = state == "Running";
        }

        private Task<Snapshot> Read() => Task.FromResult(ContractTests.Healthy with
        {
            Service = new(true, ServiceState, IdentityValid: IdentityValid), ProcessExists = ProcessExists,
            Whitelist = ["192.0.2.10"]
        });

        private Task Stop()
        {
            Assert.Equal(Original, File.ReadAllText(SavedConfig)); // Backup exists before even requesting stop.
            Steps.Add("stop");
            if (FailStop) throw new TimeoutException("synthetic stop timeout");
            ServiceState = StopPending ? "StopPending" : "Stopped"; ProcessExists = StopPending;
            if (!StopPending) Steps.Add("stopped");
            AfterStop?.Invoke();
            return Task.CompletedTask;
        }

        private Task Start()
        {
            Steps.Add("start");
            Assert.Equal("Stopped", ServiceState);
            Assert.True(ConfigDocument.Parse(File.ReadAllText(Config)).HasPolicy);
            if (FailStart) throw new TimeoutException("synthetic start timeout");
            ServiceState = StartPending ? "StartPending" : "Running"; ProcessExists = true;
            if (!StartPending) Steps.Add("running");
            return Task.CompletedTask;
        }

        private Task<OperationResult> Verify(string[] whitelist)
        {
            Steps.Add("verify"); Assert.Equal("Running", ServiceState); Assert.Equal(["192.0.2.10"], whitelist);
            return Task.FromResult(new OperationResult(!FailVerify, FailVerify ? "synthetic verification failure" : "verified"));
        }

        public Task<OperationResult> Run() => new ProfileApplication(Read, Stop, Start, Verify, (level, message) =>
        {
            Logs.Add((level, message));
            if (message.StartsWith("Profile backup verified:")) Steps.Add("backup");
            if (message.StartsWith("Profile: written config")) Steps.Add("validate");
        }, Install, Data, (source, target) =>
        {
            Steps.Add("write"); Assert.Equal("Stopped", ServiceState); Assert.False(ProcessExists);
            if (Replace != null) Replace(source, target); else File.Replace(source, target, null);
        }).RunAsync();

        public void AssertFailedClosed(OperationResult result)
        {
            Assert.False(result.Success); Assert.StartsWith("ERROR:", result.Message);
            Assert.Contains(Logs, x => x.Level == "ERROR"); Assert.DoesNotContain("start", Steps);
            Assert.Equal("Stopped", ServiceState);
            Assert.Empty(Directory.GetFiles(Install, "*.tmp"));
        }
    }

    [Theory]
    [InlineData("Running")]
    [InlineData("Stopped")]
    public async Task ExactLifecycleAndStartsEvenIfOriginallyStopped(string initialState)
    {
        var f = new Fixture(initialState); var result = await f.Run();
        Assert.True(result.Success);
        Assert.Equal(["backup", "stop", "stopped", "write", "validate", "start", "running", "verify"], f.Steps);
        var config = ConfigDocument.Parse(File.ReadAllText(f.Config));
        Assert.True(config.HasPolicy); Assert.Equal("192.0.2.10", config.Get("Whitelist"));
        Assert.Equal("203.0.113.0/24", config.Get("Blacklist")); Assert.Equal("keep", config.Get("Custom"));
        Assert.Contains("<!--keep-->", File.ReadAllText(f.Config));
        Assert.Equal(Fixture.Original, File.ReadAllText(f.SavedConfig));
        // A new loader instance after simulated restart must see the committed profile, not a cached flag.
        string committedHash = BackupService.Hash(f.Config);
        var reloaded = WindowsProbe.ReadEffectiveConfig(f.Install);
        Assert.True(reloaded.HasPolicy);
        Assert.Empty(reloaded.PolicyMismatchKeys);
        Assert.Equal(committedHash, BackupService.Hash(f.Config));
        var booting = ContractTests.Healthy with { PolicyValid = reloaded.HasPolicy, Service = new(true, "StartPending") };
        Assert.Contains(ProtectionHealth.Issues(booting), x => x.Code == "SERVICE_STOPPED");
        var running = booting with { Service = new(true, "Running"), ProcessExists = true, ProcessIdentityValid = true,
            Firewall = new(true, false, true, [], [], true) };
        Assert.DoesNotContain(ProtectionHealth.Issues(running), x => x.Code == "PROFILE_INACTIVE");
        File.WriteAllText(f.Override, "<configuration><appSettings><add key='BanTime' value='00:01:00'/></appSettings></configuration>");
        var overridden = WindowsProbe.ReadEffectiveConfig(f.Install);
        Assert.False(overridden.HasPolicy); Assert.Equal(["BanTime"], overridden.PolicyMismatchKeys);
        Assert.Equal("policy", ProtectionHealth.Issues(running with { PolicyValid = overridden.HasPolicy })
            .Single(x => x.Code == "PROFILE_INACTIVE").Section);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task StopTimeoutOrUnconfirmedStopBlocksConfigWrite(bool throws)
    {
        var f = new Fixture { FailStop = throws, StopPending = !throws };
        var result = await f.Run(); Assert.False(result.Success);
        Assert.DoesNotContain("write", f.Steps); Assert.DoesNotContain("start", f.Steps);
        Assert.Equal(Fixture.Original, File.ReadAllText(f.Config));
        Assert.Contains("Service=" + f.ServiceState, result.Message);
    }

    [Fact]
    public async Task BackupFailurePreventsStop()
    {
        var f = new Fixture(); File.Delete(f.Config);
        var result = await f.Run(); Assert.False(result.Success); Assert.Empty(f.Steps);
    }

    [Fact]
    public async Task WriteFailureLeavesOriginalAndStopsWithoutRestart()
    {
        var f = new Fixture { Replace = (_, _) => throw new IOException("synthetic write failure") };
        var result = await f.Run(); f.AssertFailedClosed(result);
        Assert.Equal(Fixture.Original, File.ReadAllText(f.Config));
        Assert.Contains("исходный config", result.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task PostReplaceFailureRestoresByteExactBackupAndNeverRestoresDatabase()
    {
        var f = new Fixture(); var hash = BackupService.Hash(f.Config);
        f.Replace = (source, target) =>
        {
            File.Replace(source, target, null);
            File.WriteAllText(Path.Combine(f.Install, "ipban.sqlite"), "new synthetic database");
            throw new IOException("synthetic failure after replace");
        };
        var result = await f.Run(); f.AssertFailedClosed(result);
        Assert.Equal(hash, BackupService.Hash(f.Config)); Assert.Contains("восстановлен из backup", result.Message);
        Assert.Equal("new synthetic database", File.ReadAllText(Path.Combine(f.Install, "ipban.sqlite")));
        Assert.Contains("Service=Stopped", result.Message);
    }

    [Fact]
    public async Task ValidationFailureRollsBackBeforeAnyStart()
    {
        var f = new Fixture();
        f.Replace = (source, target) =>
        {
            File.Replace(source, target, null);
            File.WriteAllText(f.Override, "<configuration><appSettings><add key='BanTime' value='00:01:00'/></appSettings></configuration>");
        };
        var result = await f.Run(); f.AssertFailedClosed(result);
        Assert.Equal(Fixture.Original, File.ReadAllText(f.Config)); Assert.Contains("восстановлен из backup", result.Message);
    }

    [Fact]
    public async Task ExistingPolicyOverrideBlocksBeforeBackupAndStop()
    {
        var f = new Fixture(); File.WriteAllText(f.Override, "<configuration><appSettings><add key='BanTime' value='00:01:00'/></appSettings></configuration>");
        var result = await f.Run(); Assert.False(result.Success); Assert.Empty(f.Steps);
        Assert.Equal(Fixture.Original, File.ReadAllText(f.Config));
    }

    [Fact]
    public async Task ConcurrentEditAfterStopIsNotOverwrittenByWriteOrRollback()
    {
        var f = new Fixture(); f.AfterStop = () => File.WriteAllText(f.Config, Fixture.Original + "<!--external-->");
        var result = await f.Run(); f.AssertFailedClosed(result);
        Assert.DoesNotContain("write", f.Steps); Assert.EndsWith("<!--external-->", File.ReadAllText(f.Config));
        Assert.Contains("rollback НЕ подтверждён", result.Message);
    }

    [Fact]
    public async Task ConcurrentEditAfterReplaceIsNotOverwrittenByRollback()
    {
        var f = new Fixture();
        f.Replace = (source, target) => { File.Replace(source, target, null); File.AppendAllText(target, "<!--external-->"); };
        var result = await f.Run(); f.AssertFailedClosed(result);
        Assert.EndsWith("<!--external-->", File.ReadAllText(f.Config)); Assert.Contains("rollback НЕ подтверждён", result.Message);
    }

    [Fact]
    public async Task CorruptBackupBlocksRollbackAndReportsExplicitError()
    {
        var f = new Fixture();
        f.Replace = (source, target) => { File.Replace(source, target, null); File.AppendAllText(f.SavedConfig, "changed"); throw new IOException("synthetic"); };
        var result = await f.Run(); f.AssertFailedClosed(result);
        Assert.True(ConfigDocument.Parse(File.ReadAllText(f.Config)).HasPolicy);
        Assert.Contains("rollback НЕ подтверждён", result.Message); Assert.Contains("Backup:", result.Message);
    }

    [Fact]
    public async Task RemainingProcessBlocksWriting()
    {
        var f = new Fixture(); f.AfterStop = () => f.ProcessExists = true;
        var result = await f.Run(); Assert.False(result.Success);
        Assert.DoesNotContain("write", f.Steps); Assert.DoesNotContain("start", f.Steps);
        Assert.Equal(Fixture.Original, File.ReadAllText(f.Config));
    }

    [Fact]
    public async Task FailedRollbackDoesNotStartAndIsNotReportedAsSuccess()
    {
        var f = new Fixture(); FileStream? locked = null;
        f.Replace = (source, target) => { File.Replace(source, target, null); locked = new FileStream(target, FileMode.Open, FileAccess.Read, FileShare.Read); throw new IOException("synthetic"); };
        OperationResult result;
        try { result = await f.Run(); }
        finally { locked?.Dispose(); }
        f.AssertFailedClosed(result); Assert.Contains("rollback НЕ подтверждён", result.Message);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task StartFailureOrUnconfirmedRunningCannotReachVerify(bool throws)
    {
        var f = new Fixture { FailStart = throws, StartPending = !throws };
        var result = await f.Run(); Assert.False(result.Success); Assert.DoesNotContain("verify", f.Steps);
        Assert.Contains("Config 6-24-30 записан и проверен", result.Message);
        Assert.Contains("Service=" + f.ServiceState, result.Message);
    }

    [Fact]
    public async Task VerificationFailureReportsErrorAndKnownServiceState()
    {
        var f = new Fixture { FailVerify = true }; var result = await f.Run();
        Assert.False(result.Success); Assert.Contains("Service=Running", result.Message);
        Assert.Contains(f.Logs, x => x.Level == "ERROR");
    }
}
