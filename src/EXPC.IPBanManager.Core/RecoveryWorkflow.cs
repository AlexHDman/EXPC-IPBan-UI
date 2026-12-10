namespace EXPC.IPBanManager.Core;

public interface IRecoveryHost
{
    Task<Snapshot> DiagnoseAsync();
    Task<BackupResult> BackupAsync(string operation);
    Task StopAsync(bool allowKill);
    Task RegisterAsync();
    Task DeleteRegistrationAsync();
    Task<string?> RetainDirectoryAsync();
    Task RestoreRetainedDirectoryAsync(string retained);
    Task InstallLatestAsync();
    Task RestoreAsync(BackupResult backup, bool allowMalformedSkip);
    Task ApplyPolicyAsync();
    Task StartAsync();
    // Recovery postconditions only. Firewall enforcement must not rewrite lifecycle success.
    Task<OperationResult> VerifyRecoveryAsync(bool policy, string[] whitelist, string[] blacklist);
}
public static class RecoveryWorkflow
{
    public static async Task<OperationResult> RunAsync(IRecoveryHost host, RecoveryMode mode, bool confirmed, Action<int, string>? progress = null)
    {
        if (!confirmed) throw new InvalidOperationException("Recovery requires explicit confirmation.");
        progress?.Invoke(1, "Диагностика");
        var before = await host.DiagnoseAsync();
        if (before.Classification == InstallationState.UNKNOWN || before.InstallerActive || before.PendingReboot) throw new InvalidOperationException("Неопределённое состояние, installer marker или pending reboot: сначала устраните причину.");
        if (mode == RecoveryMode.Repair && (!before.ExecutableValid || !before.ConfigValid)) throw new InvalidOperationException("Repair требует исправные EXE и XML. Выберите переустановку.");
        if (mode == RecoveryMode.ReinstallOver && before.Config && !before.ConfigValid) throw new InvalidOperationException("Повреждённый XML: Reinstall over заблокирован.");
        progress?.Invoke(3, "Stopping IPBan service");
        await host.StopAsync(mode != RecoveryMode.Repair);
        var preserved = await host.BackupAsync(mode + "-Quiescent");
        string? retained = null;
        bool installerEntered = false;
        string stage = "Recovery continuing";
        progress?.Invoke(4, stage);
        try
        {
        if (mode == RecoveryMode.Repair) { stage = "Register service"; await host.RegisterAsync(); }
        else
        {
            if (mode == RecoveryMode.ForceReinstall) retained = await host.RetainDirectoryAsync();
            stage = "Delete service registration";
            await host.DeleteRegistrationAsync();
            stage = "Install IPBan"; installerEntered = true;
            await host.InstallLatestAsync();
            stage = "Restore preserved configuration/database";
            await host.RestoreAsync(preserved, mode == RecoveryMode.ForceReinstall);
            if (mode == RecoveryMode.ForceReinstall) await host.ApplyPolicyAsync();
        }
        stage = "Start IPBan"; await host.StartAsync();
        progress?.Invoke(5, "Проверка результата");
        stage = "Verify recovery postconditions";
        var result = await host.VerifyRecoveryAsync(mode == RecoveryMode.ForceReinstall || before.PolicyValid,
            before.ConfigValid ? before.Whitelist : [], before.ConfigValid ? before.Blacklist : []);
        return result with { RetainedDirectory = retained };
        }
        catch (Exception ex)
        {
            // Before installer entry a same-volume rename is safely reversible; never overwrite a new installation.
            if (retained != null && !installerEntered)
                try { await host.RestoreRetainedDirectoryAsync(retained); }
                catch (Exception rollback) { throw new IOException($"Recovery stage: {stage}; directory rollback could not be confirmed. Backup: {preserved.Directory}. Retained: {retained}. {rollback.Message}", ex); }
            throw new IOException($"{ex.Message}\nRecovery stage: {stage}. Backup preserved: {preserved.Directory}. Retained: {retained ?? "none"}. No automatic start; run diagnostics before retry.", ex);
        }
    }
}
