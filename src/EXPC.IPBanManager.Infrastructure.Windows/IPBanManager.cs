using EXPC.IPBanManager.Core;
using Microsoft.Win32;
using System.Diagnostics;
using System.Net.Http;
using System.Security.Cryptography;
using System.ServiceProcess;
using System.Text;
using System.Text.Json;
using System.Xml;
using TimeoutException = System.TimeoutException;

namespace EXPC.IPBanManager.Infrastructure.Windows;

public sealed class IPBanManager : IRecoveryHost
{
    private readonly ProcessRunner runner = new();
    private readonly BackupService backups = new();
    private readonly SemaphoreSlim gate = new(1, 1);
    private readonly HttpClient http = new() { Timeout = TimeSpan.FromSeconds(60) };
    public WindowsProbe Probe { get; }
    public event Action<LogEntry>? Logged { add => ApplicationLog.Written += value; remove => ApplicationLog.Written -= value; }
    public event Action<int, string>? Progress;
    public ApplicationLog ApplicationLog { get; }
    public string LogPath => ApplicationLog.FilePath;
    public VersionPackage[] VersionPackages { get; private set; } = [];
    public IPBanManager(ApplicationLog? applicationLog = null) { ApplicationLog = applicationLog ?? new(); Probe = new(runner); http.DefaultRequestHeaders.UserAgent.ParseAdd("EXPC-IPBanManager/" + typeof(IPBanManager).Assembly.GetName().Version!.ToString(3)); }
    public void Log(string level, string message) => ApplicationLog.Write(level, message);
    public async Task<OperationResult> ExecuteAsync(Func<Task<OperationResult>> operation)
    {
        if (!await gate.WaitAsync(0)) return new(false, "Другая операция уже выполняется.");
        try
        {
            Paths.AssertOrdinaryDirectory(Paths.Install); Paths.AssertOrdinaryDirectory(Paths.Data);
            var result = await Task.Run(operation); Log(result.Success ? "PASS" : "WARNING", result.Message); return result;
        }
        catch (Exception ex)
        {
            ApplicationLog.Exception("Operation", ex);
            for (Exception? failure = ex; failure != null; failure = failure.InnerException)
                if (failure is LifecycleException lifecycle)
                {
                    Log("ERROR", $"Lifecycle failed: stage={lifecycle.Stage}; path={lifecycle.ResourcePath}");
                    try
                    {
                        var observed = await Task.Run(Probe.Service).WaitAsync(TimeSpan.FromSeconds(10));
                        Log("ERROR", $"Lifecycle failure service state: {observed.State}; PID={observed.Pid}; identity={(observed.IdentityValid ? "verified" : "unverified")}. No further mutation.");
                    }
                    catch (Exception inspection) { ApplicationLog.Exception("Lifecycle failure service state could not be verified; no further mutation", inspection); }
                    break;
                }
            return new(false, ex is XmlException ? "XML некорректен; операция остановлена." : BanParser.Redact(ex.Message));
        }
        finally { gate.Release(); }
    }
    public Task<Snapshot> DiagnoseAsync() => Probe.ReadAsync(true);
    private async Task<Snapshot> RequireInstallationAsync()
    {
        var s = await Probe.ReadAsync(false);
        if (s.Classification != InstallationState.HEALTHY || s.Service.State is "StartPending" or "StopPending") throw new InvalidOperationException("Установка не готова к операции. Откройте Восстановление.");
        return s;
    }
    public async Task<OperationResult> InstallAsync()
    {
        var s = await Probe.ReadAsync(false);
        if (s.Classification == InstallationState.HEALTHY) return new(true, "IPBan уже установлен.");
        if (s.Classification != InstallationState.NOT_INSTALLED || s.PendingReboot || s.InstallerActive) return new(false, "Частичная установка или pending reboot: используйте Восстановление.");
        await InstallerAsync("4.1.0");
        var after = await Probe.ReadAsync(false);
        return new(after.Classification == InstallationState.HEALTHY && after.Service.State == "Stopped" && after.Service.Startup == "Delayed Automatic", "Установка проверена: " + after.Classification + ", " + after.Service.State + ". Следующий шаг — Включить 6-24-30.");
    }
    private async Task InstallerAsync(string? version, bool requireQuiescent = false)
    {
        Progress?.Invoke(4, "Официальный installer — загрузка / установка");
        string work = Path.Combine(Paths.Data, "Operations", Guid.NewGuid().ToString("N")); Directory.CreateDirectory(work);
        string script = await http.GetStringAsync("https://raw.githubusercontent.com/DigitalRuby/IPBan/master/IPBanCore/Windows/Scripts/install_latest.ps1");
        if (!script.Contains("$autostart") || !script.Contains("$startupType")) throw new InvalidDataException("Контракт официального installer изменился.");
        string path = Path.Combine(work, "install_latest.ps1"); await File.WriteAllTextAsync(path, script, new UTF8Encoding(true));
        Log("INFO", "Official installer SHA256: " + BackupService.Hash(path));
        var command = "& '" + path.Replace("'", "''") + "' -silent $true -autostart $false -startupType 'delayed-auto'" + (version == null ? "" : " -version '4.1.0'");
        if (requireQuiescent) await AssertResourcesReleasedAsync(); // Recheck after network/download delay, immediately before installer entry.
        _ = await runner.PowerShellAsync(command, TimeSpan.FromMinutes(10), work);
        var state = await Probe.ReadAsync(false);
        if (state.Classification != InstallationState.HEALTHY || state.Service.State != "Stopped") throw new InvalidOperationException("Installer завершился без подтверждённой корректной остановленной установки.");
    }
    public Task<OperationResult> ProfileAsync() => new ProfileApplication(
        () => Probe.ReadAsync(false), () => StopAsync(false), StartAsync,
        whitelist => VerifyAsync(true, whitelist, operationOnly: true), Log).RunAsync();
    public Task<OperationResult> ApplyTrustedPresetAsync(string[] addresses)
    {
        string[] validated = TrustedPresetStore.ValidateAddresses(addresses);
        if (validated.Length == 0) return Task.FromResult(new OperationResult(true, "Private trusted list пуст; config не изменён."));
        Log("INFO", "Apply private trusted list: " + validated.Length + " entries; existing operational Whitelist will be preserved.");
        return WhitelistTransaction().RunWhitelistAsync(validated);
    }
    private ProfileApplication WhitelistTransaction() => new(
        () => Probe.ReadAsync(false), () => StopAsync(false), StartAsync,
        whitelist => VerifyAsync(false, whitelist, operationOnly: true), Log);
    public async Task<OperationResult> WhitelistAsync(string address, bool remove)
    {
        if (!remove && !ConfigDocument.IsIPv4(address)) return new(false, "Некорректный IPv4.");
        _ = await RequireInstallationAsync();
        var current = Probe.ReadEffectiveConfig().Entries("Whitelist");
        if (!remove && current.Contains(address)) return new(true, "IP уже находится в Whitelist.");
        if (remove && !current.Contains(address)) return new(true, "Запись уже отсутствует.");
        var result = await WhitelistTransaction().RunWhitelistAsync(remove ? [] : [address], remove ? address : null);
        if (!result.Success) return result;
        var fw = await Probe.FirewallAsync();
        if (remove && (!fw.Readable || fw.Whitelist.Contains(address))) return new(false, "Config сохранён, удаление из firewall Whitelist ещё не подтверждено.");
        return result;
    }
    private async Task ChangeConfigAsync(string operation, Func<ConfigDocument, bool> edit, IEnumerable<string> keys)
    {
        string content = await File.ReadAllTextAsync(Paths.Config); string oldHash = BackupService.Hash(Paths.Config);
        var config = ConfigDocument.Parse(content);
        string overridePath = Path.Combine(Paths.Install, "ipban.override.config");
        if (Paths.Exists(overridePath))
        {
            var xml = System.Xml.Linq.XDocument.Parse(await File.ReadAllTextAsync(overridePath));
            if (xml.Descendants("add").Any(x => keys.Contains((string?)x.Attribute("key")))) throw new InvalidOperationException("Настройка переопределена в ipban.override.config. Изменение заблокировано, чтобы не объявить ложный PASS.");
        }
        if (!edit(config)) return;
        var snapshot = await Probe.ReadAsync(false); var backup = await Task.Run(() => backups.Create("Config", operation, snapshot)); BackupService.Verify(backup);
        if (BackupService.Hash(Paths.Config) != oldHash) throw new IOException("Config изменён другим процессом. Запись отменена.");
        string temp = Paths.Config + ".EXPC_" + Guid.NewGuid().ToString("N") + ".tmp";
        await File.WriteAllTextAsync(temp, config.Serialize(), new UTF8Encoding(false));
        _ = ConfigDocument.Parse(await File.ReadAllTextAsync(temp));
        File.Replace(temp, Paths.Config, null);
        if (BackupService.Hash(Paths.Config) != Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(config.Serialize())))) throw new IOException("Config verification mismatch.");
        Log("PASS", "Config сохранён; backup: " + backup.Directory);
    }
    public async Task<OperationResult> UnbanAsync(string address)
    {
        if (!ConfigDocument.IsIPv4(address)) return new(false, "Некорректный IPv4.");
        var state = await RequireInstallationAsync(); if (state.Service.State != "Running") return new(false, "IPBan должен быть запущен для обработки unban.txt.");
        if (Probe.ReadEffectiveConfig().Blacklisted(address)) return new(false, "IP присутствует в постоянном Blacklist. Сначала удалите его из Blacklist.");
        string inbox = Path.Combine(Paths.Install, "unban.txt");
        if (Paths.Exists(inbox)) return new(false, "Предыдущий unban.txt ещё не обработан. Повторите после обработки.");
        var fw = await Probe.FirewallAsync(); if (!fw.Readable) return new(false, "Firewall недоступен; Unban отменён.");
        // Do not overwrite an existing request or a linked file.
        string pending = Path.Combine(Paths.Install, "EXPC-unban-" + Guid.NewGuid().ToString("N") + ".tmp");
        using (var stream = new FileStream(pending, FileMode.CreateNew, FileAccess.Write, FileShare.None)) { await stream.WriteAsync(Encoding.ASCII.GetBytes(address + Environment.NewLine)); stream.Flush(true); }
        File.Move(pending, inbox, overwrite: false);
        bool ok = await UnbanWait.UntilAsync(async () =>
        {
            var next = await Probe.FirewallAsync();
            if (!next.Readable) throw new IOException("Firewall verification недоступна.");
            return (Paths.Exists(inbox), !next.ScopeVerified || next.Blocked.Concat(next.InventoryBlocked).Any(entry => AddressContains(entry, address)));
        }, TimeSpan.FromSeconds(36), TimeSpan.FromSeconds(3));
        return new(ok, ok ? "IP removed from temporary ban." : "ATTENTION: timeout либо IP всё ещё заблокирован.");
    }
    private static bool AddressContains(string entry, string ip)
    {
        if (entry.Equals("Any", StringComparison.OrdinalIgnoreCase)) return true;
        var doc = ConfigDocument.Parse("<configuration><appSettings /></configuration>"); doc.Set("Blacklist", entry); return doc.Blacklisted(ip);
    }
    public async Task<ReleaseInfo> LatestAsync()
    {
        using var doc = JsonDocument.Parse(await http.GetStringAsync("https://api.github.com/repos/DigitalRuby/IPBan/releases/latest"));
        var root = doc.RootElement;
        string tag = root.GetProperty("tag_name").GetString() ?? ""; if (Versions.Parse(tag) is not { } version) throw new InvalidDataException("Не удалось определить latest version.");
        // The development catalog must not break the existing stable-release lookup.
        try { VersionPackages = await VersionCatalogClient.DiscoverAsync(http); }
        catch (Exception ex) when (ex is HttpRequestException or JsonException or KeyNotFoundException or InvalidOperationException or TaskCanceledException)
        { VersionPackages = []; Log("WARNING", "Version catalog unavailable; channel package state UNKNOWN."); }
        return new(version.ToString(), root.GetProperty("published_at").GetDateTimeOffset());
    }
    public async Task<OperationResult> UpdateAsync(ReleaseInfo approved)
    {
        var before = await RequireInstallationAsync();
        string decision = Versions.Decision(before.Version, approved.Version); if (decision != "UPDATE AVAILABLE") return new(decision == "UP TO DATE", decision);
        var latest = await LatestAsync(); if (latest.Version != approved.Version) return new(false, "Latest изменился; проверьте и подтвердите заново.");
        _ = await Task.Run(() => backups.Create("Update", "BeforeStop", before));
        await StopAsync(false);
        var stopped = await Probe.ReadAsync(false);
        var backup = await Task.Run(() => backups.Create("Update", "Quiescent", stopped));
        await DeleteRegistrationAsync(); await InstallerAsync(null); await RestoreAsync(backup, false); await StartAsync();
        var verification = await VerifyAsync(true, before.Whitelist); var after = await Probe.ReadAsync(false);
        bool ok = verification.Success && Versions.Parse(after.Version) == Versions.Parse(approved.Version);
        return new(ok, ok ? "Обновление проверено; профиль и Whitelist сохранены." : "ATTENTION: версия/профиль требует проверки. Используйте «Восстановить 6-24-30»; автоматическое исправление не выполнялось.");
    }
    public async Task<OperationResult> ToggleServiceAsync(bool start)
    {
        _ = await RequireInstallationAsync();
        if (start) await StartAsync(); else await StopAsync(false);
        var after = await Probe.ReadAsync(false);
        return new(after.Service.State == (start ? "Running" : "Stopped"), start ? "IPBan запущен." : "IPBan остановлен. Автоматическая блокировка отключена.");
    }
    public Task<OperationResult> RecoveryAsync(RecoveryMode mode, bool confirmed) => RecoveryWorkflow.RunAsync(this, mode, confirmed, (step, text) => { Progress?.Invoke(step, text); Log("INFO", text); });
    public async Task<OperationResult> RestartAsync()
    {
        _ = await RequireInstallationAsync();
        await StopAsync(false);
        await StartAsync();
        var after = await Probe.ReadAsync(false);
        return new(after.Service.State == "Running", after.Service.State == "Running" ? "IPBan restarted and verified." : "IPBan restart not verified; run diagnostics.");
    }
    public Task<OperationResult> RemoveAsync(bool confirmed) => RemovalWorkflow.RunAsync(new IPBanRemovalHost(this), confirmed);
    public async Task<BackupResult> BackupAsync(string operation)
    {
        await AssertResourcesReleasedAsync();
        var snapshot = await Probe.ReadAsync(false);
        var result = await Task.Run(() => backups.Create("Recovery", operation, snapshot));
        BackupService.Verify(result); LifecycleStage("PASS", "Backup completed"); Log("PASS", "Recovery backup: " + result.Directory); return result;
    }
    private void LifecycleStage(string level, string stage)
    {
        Log(level, "Lifecycle: " + stage); Progress?.Invoke(4, stage);
    }
    // Normal stop/profile/whitelist paths never force-kill. Recovery opts into its separate policy.
    public Task StopAsync(bool allowKill) => ShutdownLifecycle.RunAsync(new WindowsShutdownHost(Probe), false, false, LifecycleStage);
    Task IRecoveryHost.StopAsync(bool allowKill) => StopForRecoveryAsync(allowKill);
    public Task StopForRecoveryAsync(bool allowKill) => ShutdownLifecycle.RunAsync(new WindowsShutdownHost(Probe), allowKill, true, LifecycleStage);
    private async Task AssertResourcesReleasedAsync()
    {
        var host = new WindowsShutdownHost(Probe);
        await ShutdownLifecycle.AssertStoppedAsync(host);
        LifecycleStage("INFO", "Waiting for file handles");
        await host.WaitForFilesAsync();
        await ShutdownLifecycle.AssertStoppedAsync(host);
        LifecycleStage("PASS", "Files released");
    }
    public async Task StartAsync()
    {
        var state = Probe.Service(); if (!state.Exists || !state.IdentityValid) throw new InvalidOperationException("IPBan registration не подтверждена.");
        if (state.State != "Running") await Task.Run(() => { using var svc = new ServiceController("IPBan"); svc.Start(); });
        if (!await WaitStateAsync("Running", TimeSpan.FromSeconds(30))) throw new TimeoutException("IPBan start timeout.");
    }
    private async Task<bool> WaitStateAsync(string expected, TimeSpan timeout)
    {
        var timer = Stopwatch.StartNew(); do { var s = await Task.Run(Probe.Service); if (s.State == expected || expected == "Stopped" && !s.Exists) return true; await Task.Delay(500); } while (timer.Elapsed < timeout); return false;
    }
    public async Task RegisterAsync()
    {
        var s = Probe.Service(); if (s.Exists) { if (!s.IdentityValid) throw new InvalidOperationException("Service path mismatch."); return; }
        await ScAsync(["create", "IPBan", "binPath=", '"' + Paths.Exe + '"', "start=", "delayed-auto"]);
    }
    private async Task ScAsync(string[] args)
    {
        var result = await runner.RunAsync(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), "sc.exe"), args, TimeSpan.FromSeconds(20));
        if (result.Code != 0) throw new InvalidOperationException($"Service operation failed: {result.Code}. При 1072 требуется reboot.");
    }
    public async Task DeleteRegistrationAsync()
    {
        await AssertResourcesReleasedAsync();
        var s = Probe.Service(); if (s.Exists) { if (s.State != "Stopped" || !s.IdentityValid) throw new InvalidOperationException("Удаление регистрации требует остановленную подтверждённую службу."); await ScAsync(["delete", "IPBan"]); }
        var timer = Stopwatch.StartNew();
        do
        {
            var result = await runner.RunAsync(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), "sc.exe"), ["query", "IPBan"], TimeSpan.FromSeconds(10));
            using var key = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Services\IPBan");
            if (result.Code == 1060 && key == null) return;
            if (result.Code == 1072) break;
            if (result.Code is not (0 or 1060)) throw new InvalidOperationException("Service deletion verification failed: " + result.Code);
            await Task.Delay(500);
        } while (timer.Elapsed < TimeSpan.FromSeconds(10));
        throw new InvalidOperationException("Служба marked for deletion. Перезагрузите Windows; переустановка остановлена.");
    }
    public async Task<string?> RetainDirectoryAsync()
    {
        LifecycleStage("INFO", "Recovery continuing");
        await AssertResourcesReleasedAsync();
        Paths.AssertOrdinaryDirectory(Paths.Install);
        if (!Directory.Exists(Paths.Install)) return null;
        string target = Paths.Install + ".BROKEN_" + Guid.NewGuid().ToString("N");
        try { Directory.Move(Paths.Install, target); }
        catch (IOException ex) { throw new LifecycleException("Retain installation (atomic rename)", Paths.Install, true, ex); }
        Log("WARNING", "Старая установка сохранена: " + target); return target;
    }
    public async Task RestoreRetainedDirectoryAsync(string retained)
    {
        if (!Path.GetFullPath(retained).StartsWith(Paths.Install + ".BROKEN_", StringComparison.OrdinalIgnoreCase) || Path.GetDirectoryName(retained) != Path.GetDirectoryName(Paths.Install))
            throw new InvalidOperationException("Unexpected retained directory; rollback refused.");
        await ShutdownLifecycle.AssertStoppedAsync(new WindowsShutdownHost(Probe));
        if (Paths.Exists(Paths.Install)) throw new IOException("Rollback refused: target exists. Retained installation preserved: " + retained);
        await InstallationFiles.WaitReleasedAsync(retained, TimeSpan.FromSeconds(20));
        Directory.Move(retained, Paths.Install);
        Log("WARNING", "Retained installation restored; service/firewall rollback not assumed. Run diagnostics.");
    }
    public Task InstallLatestAsync() => InstallerAsync(null, requireQuiescent: true);
    public async Task RestoreAsync(BackupResult backup, bool allowMalformedSkip)
    {
        BackupService.Verify(backup);
        await AssertResourcesReleasedAsync();
        if (Probe.Service().State != "Stopped") throw new InvalidOperationException("Restore требует остановленную службу.");
        foreach (var file in backup.Manifest.Files)
        {
            if (!BackupService.Preserved.Contains(file.Name)) throw new InvalidDataException("Unexpected backup entry.");
            string source = Path.Combine(backup.Directory, file.Name), target = Path.Combine(Paths.Install, file.Name);
            if (file.Name == "ipban.sqlite-shm") continue;
            if (file.Name.StartsWith("ipban.sqlite", StringComparison.Ordinal) && !backup.Manifest.Quiescent) throw new InvalidOperationException("SQLite backup не подтверждён как quiescent; restore заблокирован.");
            try
            {
                if (file.Name == "ipban.config") _ = ConfigDocument.Parse(await File.ReadAllTextAsync(source));
                else if (file.Name.EndsWith(".config", StringComparison.Ordinal)) { using var reader = XmlReader.Create(source, new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null }); while (reader.Read()) { } }
            }
            catch (Exception ex) when (ex is XmlException or InvalidDataException)
            { if (!allowMalformedSkip) throw; Log("WARNING", "Повреждённый " + file.Name + " оставлен только в recovery backup."); continue; }
            if (Paths.Exists(target) && BackupService.Hash(target) == file.SHA256) continue;
            _ = backups.Create("Config", "BeforeRestore-" + file.Name, await Probe.ReadAsync(false));
            // Never truncate the live target on a failed copy. Only commit a verified complete file.
            RecoveryFileRestore.WriteVerified(source, target, file.SHA256);
            if (BackupService.Hash(target) != file.SHA256) throw new IOException("Restore hash mismatch.");
        }
    }
    public Task ApplyPolicyAsync() => ChangeConfigAsync("RecoveryProfile", c => { c.ApplyPolicy(); return true; }, ConfigDocument.Policy.Keys);
    public Task<OperationResult> VerifyRecoveryAsync(bool policy, string[] whitelist, string[] blacklist) =>
        VerifySnapshotAsync(s => ProtectionVerification.RecoveryFailures(s, policy, whitelist, blacklist), recovery: true);
    public Task<OperationResult> VerifyAsync(bool policy, string[] whitelist) => VerifyAsync(policy, whitelist, false);
    private Task<OperationResult> VerifyAsync(bool policy, string[] whitelist, bool operationOnly) =>
        VerifySnapshotAsync(s => operationOnly ? ProtectionVerification.OperationFailures(s, policy, whitelist) :
            ProtectionVerification.Failures(s, policy, whitelist));
    private async Task<OperationResult> VerifySnapshotAsync(Func<Snapshot, string[]> failures, bool recovery = false)
    {
        Snapshot s = new();
        for (int attempt = 0; attempt < 6; attempt++)
        {
            s = await Probe.ReadAsync(true);
            bool ok = failures(s).Length == 0;
            if (ok)
            {
                if (recovery)
                {
                    // Codes/counts only; never log the operational blacklist addresses.
                    var health = ProtectionHealth.Enforcement(s);
                    foreach (var delta in BlockCoverage.All(s))
                        Log(health.State is EnforcementState.Degraded or EnforcementState.Unverified ? "WARNING" : "INFO",
                            $"Post-recovery protection (separate): {health.State}; {health.Reason}; Category={delta.Category}; Family={delta.RuleFamily}; Expected={delta.ExpectedCount?.ToString() ?? "unknown"}; Effective={delta.EffectiveCount?.ToString() ?? "unknown"}; Missing={delta.MissingCount?.ToString() ?? "unknown"}");
                    return new(true, "Recovery lifecycle verified; protection health evaluated separately.");
                }
                return new(true, "Service / config / firewall / Whitelist проверены. Security и IPBan log доступны на странице Проверка.");
            }
            await Task.Delay(2000);
        }
        return new(false, (recovery ? "RECOVERY_VERIFY_FAILED[" : "PROTECTION_VERIFY_FAILED[") + string.Join(',', failures(s)) + "]");
    }
}
