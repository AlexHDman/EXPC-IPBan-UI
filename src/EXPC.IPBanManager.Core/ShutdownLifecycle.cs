using System.Diagnostics;

namespace EXPC.IPBanManager.Core;

public interface IShutdownProcess : IDisposable
{
    int Id { get; }
    string ImagePath { get; }
    bool HasExited { get; }
    Task<bool> WaitForExitAsync(TimeSpan timeout);
    void TerminateConfirmed();
}

public interface IShutdownHost
{
    string ExecutablePath { get; }
    Task<ServiceInfo> ReadServiceAsync();
    IReadOnlyList<IShutdownProcess> CaptureProcesses(ServiceInfo service);
    Task RequestStopAsync();
    Task WaitForFilesAsync();
}

public sealed class LifecycleException(string stage, string path, bool fileLocked, Exception? inner = null)
    : IOException(Describe(stage, path, fileLocked), inner)
{
    public string Stage { get; } = stage;
    public string ResourcePath { get; } = path;
    public bool FileLocked { get; } = fileLocked;
    private static string Describe(string stage, string path, bool locked)
    {
        bool copying = stage.StartsWith("Backup", StringComparison.Ordinal) || stage.StartsWith("Restore", StringComparison.Ordinal);
        string title = locked ? Path.GetFileName(path).StartsWith("ipban.sqlite", StringComparison.OrdinalIgnoreCase) ?
            "✕ База данных остаётся занятой" : "✕ Файлы IPBan остаются занятыми" : "✕ Операция остановлена";
        return title + "\n" + (copying && !locked ? "Этап копирования не завершён безопасно.\n" : "Не удалось остановить IPBan полностью.\n") +
            (locked ? "Файл всё ещё используется:\n" : "Ресурс:\n") + path + "\nЭтап: " + stage +
            "\nПовторите операцию. Если Windows требует перезагрузку — перезагрузите систему.";
    }
}

public sealed record ShutdownTimeouts(TimeSpan Service, TimeSpan Process, TimeSpan AfterKill)
{
    public static ShutdownTimeouts Default { get; } = new(TimeSpan.FromSeconds(20), TimeSpan.FromSeconds(15), TimeSpan.FromSeconds(10));
}

// STOPPED is an SCM observation, not proof that the process/kernel handles are gone.
public static class ShutdownLifecycle
{
    public static async Task RunAsync(IShutdownHost host, bool allowKill, bool checkFiles,
        Action<string, string>? stage = null, ShutdownTimeouts? timeouts = null)
    {
        timeouts ??= ShutdownTimeouts.Default;
        string current = "Determine IPBan identity";
        IReadOnlyList<IShutdownProcess> processes = [];
        try
        {
            var service = await host.ReadServiceAsync().WaitAsync(timeouts.Service); RequireIdentity(service);
            processes = host.CaptureProcesses(service);
            // Defense in depth: adapters cannot authorize an unrelated executable for termination.
            if (processes.Any(p => !p.ImagePath.Equals(host.ExecutablePath, StringComparison.OrdinalIgnoreCase)))
                throw new LifecycleException(current, host.ExecutablePath, false);
            Emit("INFO", "Stopping IPBan service");
            if (service.Exists && service.State is not ("Stopped" or "StopPending")) await host.RequestStopAsync().WaitAsync(timeouts.Service);
            bool stopped = await WaitStoppedAsync(timeouts.Service);
            if (stopped) Emit("PASS", "Service stopped");
            else if (!allowKill) throw new LifecycleException(current, host.ExecutablePath, false);
            Emit("INFO", "Waiting for IPBan process");
            var exited = await Task.WhenAll(processes.Select(p => p.WaitForExitAsync(timeouts.Process)));
            if (exited.Any(value => !value))
            {
                if (!allowKill) throw new LifecycleException(current, host.ExecutablePath, false);
                // Revalidate SCM identity immediately before touching the captured process handles.
                var beforeKill = await host.ReadServiceAsync().WaitAsync(timeouts.Service); RequireIdentity(beforeKill);
                if (beforeKill.Pid > 0 && !processes.Any(p => p.Id == beforeKill.Pid && !p.HasExited))
                    throw new LifecycleException("IPBan identity changed", host.ExecutablePath, false);
                Emit("WARNING", "Terminating positively identified IPBan process");
                foreach (var process in processes.Where(p => !p.HasExited)) process.TerminateConfirmed();
                if ((await Task.WhenAll(processes.Select(p => p.WaitForExitAsync(timeouts.AfterKill)))).Any(value => !value))
                    throw new LifecycleException("Waiting for IPBan process after termination", host.ExecutablePath, false);
            }
            if (!await WaitStoppedAsync(timeouts.AfterKill)) throw new LifecycleException("Waiting for service STOPPED", host.ExecutablePath, false);
            if (!stopped) Emit("PASS", "Service stopped");
            await AssertStoppedAsync(host);
            Emit("PASS", "IPBan process exited");
            if (checkFiles)
            {
                Emit("INFO", "Waiting for file handles");
                await host.WaitForFilesAsync();
                await AssertStoppedAsync(host); // Catch an external restart while handles were draining.
                Emit("PASS", "Files released");
            }
        }
        catch (LifecycleException) { throw; }
        catch (Exception ex) { throw new LifecycleException(current, host.ExecutablePath, false, ex); }
        finally { foreach (var process in processes) process.Dispose(); }

        void Emit(string level, string name) { current = name; stage?.Invoke(level, name); }
        async Task<bool> WaitStoppedAsync(TimeSpan timeout) => await BoundedRetry.UntilAsync(async () =>
        { var state = await host.ReadServiceAsync().WaitAsync(timeout); RequireIdentity(state); return !state.Exists || state.State == "Stopped"; }, timeout);
    }

    public static async Task AssertStoppedAsync(IShutdownHost host)
    {
        var state = await host.ReadServiceAsync().WaitAsync(TimeSpan.FromSeconds(10)); RequireIdentity(state);
        if (state.Exists && state.State != "Stopped") throw new LifecycleException("Verify service STOPPED", host.ExecutablePath, false);
        var current = host.CaptureProcesses(state);
        try { if (current.Any(p => !p.HasExited)) throw new LifecycleException("Verify IPBan process exited", host.ExecutablePath, false); }
        finally { foreach (var process in current) process.Dispose(); }
    }
    private static void RequireIdentity(ServiceInfo service)
    { if (!service.IdentityValid) throw new LifecycleException("Determine IPBan service identity", service.ImagePath, false); }
}

public static class BoundedRetry
{
    public static async Task<bool> UntilAsync(Func<Task<bool>> condition, TimeSpan timeout)
    {
        var clock = Stopwatch.StartNew(); int delay = 100;
        while (true)
        {
            if (await condition()) return true;
            var remaining = timeout - clock.Elapsed;
            if (remaining <= TimeSpan.Zero) return false;
            await Task.Delay(TimeSpan.FromMilliseconds(Math.Min(delay, remaining.TotalMilliseconds)));
            delay = Math.Min(delay * 2, 1000);
        }
    }
}
