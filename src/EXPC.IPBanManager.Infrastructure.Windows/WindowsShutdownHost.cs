using EXPC.IPBanManager.Core;
using Microsoft.Win32.SafeHandles;
using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.ServiceProcess;
using System.Text;

namespace EXPC.IPBanManager.Infrastructure.Windows;

public sealed class WindowsShutdownHost(WindowsProbe probe) : IShutdownHost
{
    public string ExecutablePath => Paths.Exe;
    public Task<ServiceInfo> ReadServiceAsync() => Task.Run(probe.Service);
    public Task RequestStopAsync() => Task.Run(() =>
    {
        using var service = new ServiceController("IPBan"); service.Refresh();
        if (service.Status is not (ServiceControllerStatus.Stopped or ServiceControllerStatus.StopPending)) service.Stop();
    });
    public Task WaitForFilesAsync() => InstallationFiles.WaitReleasedAsync(Paths.Install, TimeSpan.FromSeconds(20));
    public IReadOnlyList<IShutdownProcess> CaptureProcesses(ServiceInfo service)
    {
        Paths.AssertOrdinaryDirectory(Paths.Install);
        var ids = new HashSet<int>();
        foreach (var candidate in Process.GetProcessesByName(Path.GetFileNameWithoutExtension(Paths.Exe)))
            using (candidate) ids.Add(candidate.Id);
        if (service.Pid > 0) ids.Add(service.Pid);
        var result = new List<IShutdownProcess>();
        try
        {
            foreach (int id in ids)
            {
                var captured = IdentifiedProcess.Open(id, Paths.Exe);
                if (captured == null) continue; // Already exited. Service/process state is checked again later.
                if (!captured.ImagePath.Equals(Paths.Exe, StringComparison.OrdinalIgnoreCase))
                {
                    captured.Dispose();
                    if (id == service.Pid) throw new LifecycleException("Service PID image mismatch", Paths.Exe, false);
                    continue; // Unrelated same-name process: never kill or wait on it.
                }
                result.Add(captured);
            }
            return result;
        }
        catch { foreach (var process in result) process.Dispose(); throw; }
    }
}

// The kernel handle is kept from identity capture through wait/termination. Never reopen a PID to kill.
public sealed class IdentifiedProcess : IShutdownProcess
{
    private readonly SafeProcessHandle handle;
    private readonly string expectedPath;
    public int Id { get; }
    public string ImagePath { get; }
    private IdentifiedProcess(int id, SafeProcessHandle handle, string expectedPath)
    { Id = id; this.handle = handle; this.expectedPath = Path.GetFullPath(expectedPath); ImagePath = ReadImage(); }
    public static IdentifiedProcess? Open(int id, string expectedPath)
    {
        var handle = OpenProcess(0x00100000 | 0x1000 | 0x0001, false, id); // SYNCHRONIZE, QUERY_LIMITED_INFORMATION, TERMINATE
        if (handle.IsInvalid)
        {
            int error = Marshal.GetLastWin32Error(); handle.Dispose();
            if (error == 87) return null;
            throw new Win32Exception(error);
        }
        try { return new(id, handle, expectedPath); }
        catch { handle.Dispose(); throw; }
    }
    public bool HasExited => Wait(0);
    public Task<bool> WaitForExitAsync(TimeSpan timeout) => Task.Run(() => Wait((uint)Math.Clamp(timeout.TotalMilliseconds, 0, int.MaxValue)));
    private bool Wait(uint milliseconds)
    {
        uint result = WaitForSingleObject(handle, milliseconds);
        return result switch { 0 => true, 258 => false, _ => throw new Win32Exception(Marshal.GetLastWin32Error()) };
    }
    public void TerminateConfirmed()
    {
        if (HasExited) return;
        if (!ImagePath.Equals(expectedPath, StringComparison.OrdinalIgnoreCase) || !ReadImage().Equals(expectedPath, StringComparison.OrdinalIgnoreCase))
            throw new LifecycleException("Process image mismatch; termination refused", ImagePath, false);
        if (!TerminateProcess(handle, 1) && !HasExited) throw new Win32Exception(Marshal.GetLastWin32Error());
    }
    private string ReadImage()
    {
        var path = new StringBuilder(32768); int length = path.Capacity;
        if (!QueryFullProcessImageName(handle, 0, path, ref length)) throw new Win32Exception(Marshal.GetLastWin32Error());
        return Path.GetFullPath(path.ToString());
    }
    public void Dispose() => handle.Dispose();
    [DllImport("kernel32.dll", SetLastError = true)] private static extern SafeProcessHandle OpenProcess(uint access, [MarshalAs(UnmanagedType.Bool)] bool inherit, int id);
    [DllImport("kernel32.dll", SetLastError = true)] private static extern uint WaitForSingleObject(SafeProcessHandle handle, uint milliseconds);
    [DllImport("kernel32.dll", SetLastError = true)] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool TerminateProcess(SafeProcessHandle handle, uint code);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)] [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool QueryFullProcessImageName(SafeProcessHandle handle, int flags, StringBuilder path, ref int size);
}
