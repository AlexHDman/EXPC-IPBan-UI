using System.Diagnostics;

namespace EXPC.IPBanManager.Infrastructure.Windows;

public static class RunningProcessIdentity
{
    // Read-only verification of the SCM PID, not a name/substring match or a kill handle.
    public static bool Matches(int servicePid, string expectedPath)
    {
        if (servicePid <= 0) return false;
        try
        {
            using var process = Process.GetProcessById(servicePid);
            return !process.HasExited && process.MainModule?.FileName is { } image &&
                Path.GetFullPath(image).Equals(Path.GetFullPath(expectedPath), StringComparison.OrdinalIgnoreCase) && !process.HasExited;
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or System.ComponentModel.Win32Exception or NotSupportedException)
        { return false; }
    }
}
