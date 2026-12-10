using EXPC.IPBanManager.Core;

namespace EXPC.IPBanManager.Infrastructure.Windows;

public static class RecoveryFileRestore
{
    public static void WriteVerified(string source, string target, string expectedHash)
    {
        Paths.AssertOrdinaryDirectory(Path.GetDirectoryName(target)!);
        string staging = target + ".EXPC_restore_" + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            File.Copy(source, staging, false);
            if (BackupService.Hash(staging) != expectedHash) throw new InvalidDataException("Staged restore hash mismatch.");
            if (Paths.Exists(target)) File.Replace(staging, target, null); else File.Move(staging, target);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
        { throw new LifecycleException("Restore verified file", target, (ex.HResult & 0xffff) is 32 or 33, ex); }
        finally { if (File.Exists(staging)) File.Delete(staging); }
    }
}
