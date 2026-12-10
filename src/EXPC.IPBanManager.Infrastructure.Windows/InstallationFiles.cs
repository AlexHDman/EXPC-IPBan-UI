using EXPC.IPBanManager.Core;
using Microsoft.Win32.SafeHandles;
using System.ComponentModel;
using System.Runtime.InteropServices;

namespace EXPC.IPBanManager.Infrastructure.Windows;

public static class InstallationFiles
{
    public static async Task WaitReleasedAsync(string directory, TimeSpan timeout)
    {
        string blocked = directory;
        bool released = await BoundedRetry.UntilAsync(() =>
        {
            var handles = new List<SafeFileHandle>();
            try
            {
                Paths.AssertOrdinaryDirectory(directory);
                if (!Paths.Exists(directory)) return Task.FromResult(true);
                // Hold all probes together. No copy/delete/truncation, including SQLite WAL/journal and runtime DLLs.
                var paths = EnumerateTree(directory).Prepend(directory).ToArray();
                foreach (string path in paths)
                {
                    blocked = path;
                    var handle = CreateFile(path, 0x80000000 | 0x00010000, 0, 0, 3, 0x02000000, 0); // READ + DELETE access, OPEN_EXISTING
                    if (handle.IsInvalid)
                    {
                        int error = Marshal.GetLastWin32Error(); handle.Dispose();
                        if (error is 32 or 33) return Task.FromResult(false);
                        throw new LifecycleException("Waiting for file handles", path, false, new Win32Exception(error));
                    }
                    handles.Add(handle);
                }
                return Task.FromResult(true);
            }
            finally { foreach (var handle in handles) handle.Dispose(); }
        }, timeout);
        if (!released) throw new LifecycleException("Waiting for file handles", blocked, true);
    }
    private static IEnumerable<string> EnumerateTree(string directory)
    {
        foreach (string entry in Directory.EnumerateFileSystemEntries(directory))
        {
            var attributes = File.GetAttributes(entry);
            if ((attributes & FileAttributes.ReparsePoint) != 0) throw new LifecycleException("Reparse entry refused", entry, false);
            yield return entry;
            if ((attributes & FileAttributes.Directory) != 0) foreach (string nested in EnumerateTree(entry)) yield return nested;
        }
    }
    [DllImport("kernel32.dll", EntryPoint = "CreateFileW", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern SafeFileHandle CreateFile(string name, uint access, uint share, nint security, uint creation, uint flags, nint template);
}
