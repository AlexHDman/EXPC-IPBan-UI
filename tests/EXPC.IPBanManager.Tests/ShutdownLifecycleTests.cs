using EXPC.IPBanManager.Core;
using EXPC.IPBanManager.Infrastructure.Windows;
using System.Diagnostics;
using Xunit;

namespace EXPC.IPBanManager.Tests;

public sealed class ShutdownLifecycleTests
{
    private static readonly ShutdownTimeouts Short = new(TimeSpan.FromMilliseconds(40), TimeSpan.FromMilliseconds(60), TimeSpan.FromMilliseconds(60));
    private sealed class Child : IShutdownProcess
    {
        public int Id => 42;
        public string ImagePath { get; init; } = Paths.Exe;
        public bool HasExited { get; set; }
        public bool ExitAfterWait, ExitAfterKill = true;
        public int Kills, Waits;
        public async Task<bool> WaitForExitAsync(TimeSpan timeout)
        { Waits++; if (HasExited) return true; await Task.Delay(TimeSpan.FromMilliseconds(Math.Min(10, timeout.TotalMilliseconds))); if (ExitAfterWait) HasExited = true; return HasExited; }
        public void TerminateConfirmed() { Kills++; if (ExitAfterKill) HasExited = true; }
        public void Dispose() { }
    }
    private sealed class Host : IShutdownHost
    {
        public Child Process = new();
        public string ExecutablePath => Paths.Exe;
        public ServiceInfo Service = new(true, "Running", 42, ImagePath: Paths.Exe);
        public bool StopStuck, ChangePid, Respawn;
        public List<string> Steps = [];
        public Func<Task>? Files;
        public Task<ServiceInfo> ReadServiceAsync() => Task.FromResult(ChangePid && Process.Waits > 0 ? Service with { Pid = 99 } : Service);
        public IReadOnlyList<IShutdownProcess> CaptureProcesses(ServiceInfo service) => !Process.HasExited ? [Process] : Respawn ? [new Child()] : [];
        public Task RequestStopAsync() { Steps.Add("stop"); if (!StopStuck) Service = Service with { State = "Stopped", Pid = 0 }; return Task.CompletedTask; }
        public async Task WaitForFilesAsync() { Steps.Add("files"); Assert.True(Process.HasExited); if (Files != null) await Files(); }
    }

    [Fact] public async Task StoppedServiceDoesNotPermitFilesWhileProcessAlive()
    {
        var host = new Host { Service = new(true, "Stopped") };
        var error = await Assert.ThrowsAsync<LifecycleException>(() => ShutdownLifecycle.RunAsync(host, false, true, timeouts: Short));
        Assert.Equal("Waiting for IPBan process", error.Stage); Assert.DoesNotContain("files", host.Steps); Assert.Equal(0, host.Process.Kills);
    }
    [Fact] public async Task DelayedProcessExitIsWaitedWithoutKill()
    {
        var host = new Host { Process = new() { ExitAfterWait = true } }; var stages = new List<string>();
        await ShutdownLifecycle.RunAsync(host, true, true, (_, stage) => stages.Add(stage), Short);
        Assert.Equal(0, host.Process.Kills); Assert.Equal(["stop", "files"], host.Steps);
        Assert.Equal(["Stopping IPBan service", "Service stopped", "Waiting for IPBan process", "IPBan process exited", "Waiting for file handles", "Files released"], stages);
    }
    [Fact] public async Task RecoveryKillsOnlyAfterGracePeriodThenWaitsAgain()
    {
        var host = new Host(); await ShutdownLifecycle.RunAsync(host, true, true, timeouts: Short);
        Assert.Equal(1, host.Process.Kills); Assert.Equal(2, host.Process.Waits); Assert.Contains("files", host.Steps);
    }
    [Fact] public async Task KillSuccessWithoutConfirmedExitStillFailsClosed()
    {
        var host = new Host { Process = new() { ExitAfterKill = false } };
        await Assert.ThrowsAsync<LifecycleException>(() => ShutdownLifecycle.RunAsync(host, true, true, timeouts: Short));
        Assert.DoesNotContain("files", host.Steps);
    }
    [Fact] public async Task WrongImageNeverGetsStoppedOrKilled()
    {
        var host = new Host { Process = new() { ImagePath = @"C:\Unrelated\DigitalRuby.IPBan.exe" } };
        await Assert.ThrowsAsync<LifecycleException>(() => ShutdownLifecycle.RunAsync(host, true, true, timeouts: Short));
        Assert.Empty(host.Steps); Assert.Equal(0, host.Process.Kills);
    }
    [Fact] public async Task ChangedServicePidNeverAuthorizesKill()
    {
        var host = new Host { ChangePid = true };
        await Assert.ThrowsAsync<LifecycleException>(() => ShutdownLifecycle.RunAsync(host, true, true, timeouts: Short));
        Assert.Equal(0, host.Process.Kills); Assert.DoesNotContain("files", host.Steps);
    }
    [Fact] public async Task NewProcessAfterExitBlocksFilesystem()
    {
        var host = new Host { Respawn = true, Process = new() { ExitAfterWait = true } };
        await Assert.ThrowsAsync<LifecycleException>(() => ShutdownLifecycle.RunAsync(host, true, true, timeouts: Short));
        Assert.DoesNotContain("files", host.Steps);
    }
    [Fact] public async Task UnconfirmedServiceStopFailsClosedEvenWhenProcessExited()
    {
        var host = new Host { StopStuck = true, Process = new() { HasExited = true } };
        await Assert.ThrowsAsync<LifecycleException>(() => ShutdownLifecycle.RunAsync(host, true, true, timeouts: Short));
        Assert.DoesNotContain("files", host.Steps);
    }
    [Fact] public async Task RestartWhileWaitingForFilesFailsClosed()
    {
        var host = new Host { Process = new() { ExitAfterWait = true } };
        host.Files = () => { host.Service = host.Service with { State = "Running" }; return Task.CompletedTask; };
        await Assert.ThrowsAsync<LifecycleException>(() => ShutdownLifecycle.RunAsync(host, false, true, timeouts: Short));
    }
}
