namespace EXPC.IPBanManager.Core;

public interface IRemovalHost
{
    Task<Snapshot> DiagnoseAsync();
    Task InspectFirewallAsync();
    Task<BackupResult> BackupAsync(string operation);
    Task StopAsync(bool allowKill);
    Task DeleteRegistrationAsync();
    Task RemoveFirewallAsync();
    Task<string?> RetainDirectoryAsync();
    Task RestoreRetainedDirectoryAsync(string retained);
    Task<bool> VerifyAbsentAsync();
}

// User-approved GUI operation, never invoked by the Manager's Windows uninstaller.
public static class RemovalWorkflow
{
    public static async Task<OperationResult> RunAsync(IRemovalHost host, bool confirmed)
    {
        if (!confirmed) throw new InvalidOperationException("Full IPBan removal requires explicit confirmation.");
        var before = await host.DiagnoseAsync();
        if (before.Classification == InstallationState.UNKNOWN || before.Error.Length > 0 || !before.Service.IdentityValid || before.PendingReboot || before.InstallerActive)
            throw new InvalidOperationException("Removal blocked: unknown identity, pending installer or Windows restart.");
        await host.InspectFirewallAsync();
        // Removal does not authorize forced termination; offer Recovery when graceful shutdown fails.
        await host.StopAsync(false);
        var backup = await host.BackupAsync("FullRemoval-Quiescent");
        string? retained = await host.RetainDirectoryAsync(); // Atomic rename before service/rule deletion.
        string stage = "Delete service registration";
        try
        {
        await host.DeleteRegistrationAsync(); // Reboot / marked-for-deletion stops the sequence here.
        stage = "Remove confirmed IPBan firewall rules";
        await host.RemoveFirewallAsync();
        stage = "Verify absence";
        bool absent = await host.VerifyAbsentAsync();
        return new(absent, absent ? "IPBan removal verified. Backups and the old installation are retained." :
            "IPBan removal is incomplete. Run diagnostics; do not reinstall until the state is verified.", retained);
        }
        catch (Exception ex)
        {
            if (retained != null)
                try { await host.RestoreRetainedDirectoryAsync(retained); }
                catch (Exception rollback) { throw new IOException($"Removal stage: {stage}; directory rollback not confirmed. Backup: {backup.Directory}. Retained: {retained}. {rollback.Message}", ex); }
            // Never claim service/firewall rollback: only the retained directory is put back.
            throw new IOException($"{ex.Message}\nRemoval stage: {stage}. Backup: {backup.Directory}. Directory restored: {retained != null}. Run diagnostics before retry.", ex);
        }
    }
}
