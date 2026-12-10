using EXPC.IPBanManager.Core;
using System.Security.Cryptography;
using System.Text;
using System.Xml.Linq;

namespace EXPC.IPBanManager.Infrastructure.Windows;

// Shared stopped-service config transaction. Recovery retains its existing workflow.
public sealed class ProfileApplication(
    Func<Task<Snapshot>> readState,
    Func<Task> stopAndWait,
    Func<Task> startAndWait,
    Func<string[], Task<OperationResult>> verify,
    Action<string, string> log,
    string install = Paths.Install,
    string data = Paths.Data,
    Action<string, string>? replaceFile = null)
{
    private string ConfigPath => Path.Combine(install, "ipban.config");
    private string OverridePath => Path.Combine(install, "ipban.override.config");

    public Task<OperationResult> RunAsync() => RunCoreAsync(null, null);

    public Task<OperationResult> RunWhitelistAsync(string[] addresses, string? removeAddress = null)
        => RunCoreAsync(TrustedPresetStore.ValidateAddresses(addresses), removeAddress);

    private async Task<OperationResult> RunCoreAsync(string[]? addresses, string? removeAddress)
    {
        BackupResult? backup = null;
        bool profile = addresses == null;
        string operation = profile ? "Profile" : "Whitelist", subject = profile ? "6-24-30" : "Whitelist";
        IEnumerable<string> keys = profile ? ConfigDocument.Policy.Keys : ["Whitelist"];
        string stage = "preflight", originalHash = "", candidateHash = "", temp = "";
        bool writing = false, validated = false;
        try
        {
            Paths.AssertOrdinaryDirectory(install); Paths.AssertOrdinaryDirectory(data);
            var before = await readState();
            if (before.Classification != InstallationState.HEALTHY || before.Service.State is not ("Running" or "Stopped"))
                throw new InvalidOperationException("Config transaction requires a healthy installation and stable service state.");
            CheckOverrides(keys);
            stage = "backup";
            Paths.AssertOrdinaryDirectory(Path.Combine(data, "Backups", "Config"));
            backup = new BackupService(install, data).Create("Config", profile ? "Profile62430" : removeAddress == null ? "WhitelistMerge" : "WhitelistRemove", before);
            BackupService.Verify(backup);
            var saved = backup.Manifest.Files.Single(f => f.Name == "ipban.config");
            originalHash = saved.SHA256;
            var config = ConfigDocument.Parse(await File.ReadAllTextAsync(Path.Combine(backup.Directory, saved.Name)));
            if (profile) config.ApplyPolicy();
            else
            {
                // Existing native expressions survive; only new entries require strict single IPv4.
                var merged = config.Entries("Whitelist").Concat(addresses!).Distinct(StringComparer.OrdinalIgnoreCase);
                if (removeAddress != null) merged = merged.Where(value => !value.Equals(removeAddress, StringComparison.OrdinalIgnoreCase));
                config.Set("Whitelist", string.Join(',', merged));
            }
            string[] expectedWhitelist = profile ? before.Whitelist : config.Entries("Whitelist");
            bool Valid(ConfigDocument candidate) => profile ? candidate.HasPolicy : candidate.Get("Whitelist") == config.Get("Whitelist");
            var bytes = Encoding.UTF8.GetBytes(config.Serialize());
            candidateHash = Convert.ToHexString(SHA256.HashData(bytes));
            AssertConfigHash(originalHash);
            log("PASS", operation + " backup verified: " + backup.Directory);

            stage = "stop / wait stopped";
            log("INFO", operation + ": stop service and wait Stopped.");
            await stopAndWait();
            RequireStopped(await readState());
            log("PASS", operation + ": service Stopped; no IPBan process.");

            stage = "write config";
            writing = true;
            CheckOverrides(keys);
            AssertConfigHash(originalHash);
            temp = ConfigPath + ".EXPC_" + Guid.NewGuid().ToString("N") + ".tmp";
            await WriteNewAsync(temp, bytes);
            if (!Valid(ConfigDocument.Parse(await File.ReadAllTextAsync(temp)))) throw new InvalidDataException("Staged config validation failed.");
            RequireStopped(await readState());
            CheckOverrides(keys);
            AssertConfigHash(originalHash);
            (replaceFile ?? ((source, target) => File.Replace(source, target, null)))(temp, ConfigPath);

            stage = "validate config";
            AssertConfigHash(candidateHash);
            if (!Valid(ConfigDocument.Parse(await File.ReadAllTextAsync(ConfigPath)))) throw new InvalidDataException("Written config validation failed.");
            CheckOverrides(keys);
            RequireStopped(await readState());
            writing = false; validated = true;
            log("PASS", operation + ": written config / SHA-256 / " + subject + " validated.");

            stage = "start / wait running";
            log("INFO", operation + ": start service and wait Running.");
            await startAndWait();
            var running = await readState();
            if (!running.Service.Exists || !running.Service.IdentityValid || running.Service.State != "Running")
                throw new InvalidOperationException("Running service was not confirmed.");
            log("PASS", operation + ": service Running.");
            stage = "verify";
            var result = await verify(expectedWhitelist);
            if (!profile) { AssertConfigHash(candidateHash); CheckOverrides(keys); }
            if (!result.Success) return Failure(subject, stage, result.Message + " Config " + subject + " проверен; " + await ServiceSummaryAsync(), backup);
            return result;
        }
        catch (Exception ex)
        {
            string configState = validated ? "Config " + subject + " записан и проверен." : "Config этой операцией не изменён.";
            if (!profile && validated && stage == "verify") configState = "Запись Whitelist была проверена; итоговое состояние config НЕ подтверждено, требуется диагностика.";
            if (writing && backup != null) configState = await RollbackAsync(backup, originalHash, candidateHash);
            return Failure(subject, stage, $"{ex.GetType().Name} (0x{ex.HResult:X8}). {configState} {await ServiceSummaryAsync()}", backup);
        }
        finally
        {
            if (temp.Length > 0 && File.Exists(temp))
            {
                try { File.Delete(temp); }
                catch (Exception ex) { log("WARNING", operation + " temporary file retained: " + ex.GetType().Name); }
            }
        }
    }

    private async Task<string> RollbackAsync(BackupResult backup, string originalHash, string candidateHash)
    {
        string temp = "";
        try
        {
            RequireStopped(await readState());
            BackupService.Verify(backup);
            AssertOrdinaryConfig();
            string currentHash = BackupService.Hash(ConfigPath);
            if (currentHash == originalHash) return "Исходный config подтверждён по backup / SHA-256. Автозапуск отменён.";
            // Never overwrite another writer's data, nor restore live SQLite from a pre-stop backup.
            if (currentHash != candidateHash) throw new IOException("Config changed externally; automatic restore is unsafe.");
            var saved = Path.Combine(backup.Directory, "ipban.config");
            _ = ConfigDocument.Parse(await File.ReadAllTextAsync(saved));
            temp = ConfigPath + ".EXPC_restore_" + Guid.NewGuid().ToString("N") + ".tmp";
            await WriteNewAsync(temp, await File.ReadAllBytesAsync(saved));
            RequireStopped(await readState());
            AssertConfigHash(candidateHash);
            File.Replace(temp, ConfigPath, null);
            AssertConfigHash(originalHash);
            RequireStopped(await readState());
            return "Config восстановлен из backup; SHA-256 подтверждён. Автозапуск отменён.";
        }
        catch (Exception ex)
        {
            return "Автоматический rollback НЕ подтверждён (" + ex.GetType().Name + "). Автозапуск отменён; требуется ручная проверка config / backup.";
        }
        finally
        {
            if (temp.Length > 0 && File.Exists(temp))
            {
                try { File.Delete(temp); }
                catch (Exception ex) { log("WARNING", "Profile restore temporary file retained: " + ex.GetType().Name); }
            }
        }
    }

    private OperationResult Failure(string subject, string stage, string detail, BackupResult? backup)
    {
        string message = $"ERROR: применение {subject} остановлено на этапе {stage}. {detail}" + (backup == null ? "" : " Backup: " + backup.Directory);
        log("ERROR", message);
        return new(false, message);
    }

    private async Task<string> ServiceSummaryAsync()
    {
        try { var state = await readState(); return $"Service={state.Service.State}; ProcessExists={state.ProcessExists}; IdentityValid={state.Service.IdentityValid}."; }
        catch (Exception ex) { return "Service state НЕ подтверждено: " + ex.GetType().Name + "; требуется диагностика."; }
    }

    private static void RequireStopped(Snapshot state)
    {
        if (!state.Service.Exists || !state.Service.IdentityValid || state.Service.State != "Stopped" || state.ProcessExists)
            throw new InvalidOperationException("A stopped, identified service with no IPBan process is required.");
    }

    private void AssertOrdinaryConfig()
    {
        Paths.AssertOrdinaryDirectory(install);
        if ((File.GetAttributes(ConfigPath) & FileAttributes.ReparsePoint) != 0) throw new IOException("Config is a reparse point.");
    }

    private void AssertConfigHash(string hash)
    {
        AssertOrdinaryConfig();
        if (BackupService.Hash(ConfigPath) != hash) throw new IOException("Config hash mismatch; concurrent change or failed write.");
    }

    private void CheckOverrides(IEnumerable<string> keys)
    {
        if (!Paths.Exists(OverridePath)) return;
        if ((File.GetAttributes(OverridePath) & FileAttributes.ReparsePoint) != 0) throw new IOException("Override is a reparse point.");
        var xml = XDocument.Parse(File.ReadAllText(OverridePath));
        if (xml.Descendants("add").Any(x => keys.Contains((string?)x.Attribute("key") ?? "")))
            throw new InvalidOperationException("Setting overridden in ipban.override.config; config transaction blocked.");
    }

    private static async Task WriteNewAsync(string path, byte[] content)
    {
        using var stream = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None);
        await stream.WriteAsync(content); stream.Flush(true);
    }
}
