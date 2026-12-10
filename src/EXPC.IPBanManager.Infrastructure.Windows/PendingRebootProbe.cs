using EXPC.IPBanManager.Core;
using Microsoft.Win32;

namespace EXPC.IPBanManager.Infrastructure.Windows;

public static class PendingRebootProbe
{
    public const string CBSKey = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Component Based Servicing\RebootPending";
    public const string WindowsUpdateKey = @"SOFTWARE\Microsoft\Windows\CurrentVersion\WindowsUpdate\Auto Update\RebootRequired";
    public const string SessionManagerKey = @"SYSTEM\CurrentControlSet\Control\Session Manager";

    public static PendingRebootEvidence Read()
    {
        using var registry = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64);
        using var cbs = registry.OpenSubKey(CBSKey, writable: false);
        using var update = registry.OpenSubKey(WindowsUpdateKey, writable: false);
        using var session = registry.OpenSubKey(SessionManagerKey, writable: false);
        var raw = session?.GetValue("PendingFileRenameOperations", null, RegistryValueOptions.DoNotExpandEnvironmentNames);
        if (raw != null && raw is not string[]) throw new InvalidDataException("Unexpected pending-file registry value type.");
        var entries = raw as string[] ?? [];
        return Classify(cbs != null, update != null, entries, Paths.Install);
    }

    public static PendingRebootEvidence Classify(bool cbs, bool windowsUpdate, IReadOnlyList<string> operations, string installation)
    {
        int count = 0; bool affects = false;
        for (int i = 0; i < operations.Count; i += 2)
        {
            if (!string.IsNullOrWhiteSpace(operations[i])) count++;
            affects |= Targets(operations[i], installation);
            if (i + 1 < operations.Count) affects |= Targets(operations[i + 1], installation);
        }
        return new(cbs, windowsUpdate, count, affects);
    }

    private static bool Targets(string path, string installation)
    {
        path = path.Trim().TrimStart('!');
        if (path.StartsWith(@"\??\", StringComparison.Ordinal) || path.StartsWith(@"\\?\", StringComparison.Ordinal)) path = path[4..];
        if (!Path.IsPathFullyQualified(path)) return false;
        try
        {
            string candidate = Path.GetFullPath(path).TrimEnd('\\');
            string root = Path.GetFullPath(installation).TrimEnd('\\');
            return candidate.Equals(root, StringComparison.OrdinalIgnoreCase) || candidate.StartsWith(root + "\\", StringComparison.OrdinalIgnoreCase);
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException) { return false; }
    }
}
