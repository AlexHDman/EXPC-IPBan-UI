using EXPC.IPBanManager.Core;
using Microsoft.Win32;
using System.Diagnostics;
using System.Diagnostics.Eventing.Reader;
using System.Management;
using System.ServiceProcess;
using System.Text;
using System.Text.Json;
using TimeoutException = System.TimeoutException;

namespace EXPC.IPBanManager.Infrastructure.Windows;

public static class Paths
{
    public const string Install = @"C:\Program Files\IPBan";
    public const string Exe = Install + @"\DigitalRuby.IPBan.exe";
    public const string Config = Install + @"\ipban.config";
    public const string Data = @"C:\ProgramData\EXPC\IPBanManager";
    public static bool Exists(string path)
    {
        try { _ = File.GetAttributes(path); return true; }
        catch (FileNotFoundException) { return false; }
        catch (DirectoryNotFoundException) { return false; }
    }
    public static void AssertOrdinaryDirectory(string path)
    {
        for (var d = new DirectoryInfo(path); d != null; d = d.Parent)
            if (d.Exists && (d.Attributes & FileAttributes.ReparsePoint) != 0) throw new IOException("Reparse point в рабочем пути: операция остановлена.");
    }
}
public sealed class ProcessRunner
{
    public async Task<(int Code, string Output)> RunAsync(string executable, IEnumerable<string> arguments, TimeSpan timeout, string? temp = null)
    {
        var start = new ProcessStartInfo(executable) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true, StandardOutputEncoding = Encoding.UTF8, StandardErrorEncoding = Encoding.UTF8 };
        foreach (var a in arguments) start.ArgumentList.Add(a);
        if (temp != null) { start.Environment["TEMP"] = temp; start.Environment["TMP"] = temp; }
        using var process = new Process { StartInfo = start };
        if (!process.Start()) throw new IOException("Не удалось запустить системную операцию.");
        var stdout = process.StandardOutput.ReadToEndAsync(); var stderr = process.StandardError.ReadToEndAsync();
        using var deadline = new CancellationTokenSource(timeout);
        try { await process.WaitForExitAsync(deadline.Token); }
        catch (OperationCanceledException) { if (!process.HasExited) process.Kill(entireProcessTree: true); throw new TimeoutException("Системная операция превысила timeout. Требуется диагностика состояния."); }
        return (process.ExitCode, (await stdout) + (await stderr));
    }
    public async Task<string> PowerShellAsync(string script, TimeSpan? timeout = null, string? temp = null)
    {
        var code = "[Console]::OutputEncoding=[Text.Encoding]::UTF8; $ErrorActionPreference='Stop'; $ProgressPreference='SilentlyContinue'; $WarningPreference='SilentlyContinue'; " + script;
        var result = await RunAsync(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), @"WindowsPowerShell\v1.0\powershell.exe"), ["-NoLogo", "-NoProfile", "-NonInteractive", "-ExecutionPolicy", "Bypass", "-EncodedCommand", Convert.ToBase64String(Encoding.Unicode.GetBytes(code))], timeout ?? TimeSpan.FromSeconds(30), temp);
        if (result.Code != 0) throw new IOException($"PowerShell exit={result.Code}. См. диагностику операции; raw output не сохраняется для защиты private data.");
        return result.Output;
    }
}
public enum ProbeStage { Service, Config, Firewall, Telemetry }
public sealed class WindowsProbe(ProcessRunner runner)
{
    private string lastTransition = "";
    private DateTime transitionAt = DateTime.UtcNow;
    public ServiceInfo Service()
    {
        using var search = new ManagementObjectSearcher("SELECT State, ProcessId, StartMode, PathName FROM Win32_Service WHERE Name='IPBan'");
        using var results = search.Get();
        foreach (ManagementObject item in results)
        {
            using (item)
            {
                string raw = Convert.ToString(item["PathName"]) ?? "";
                string mode = Convert.ToString(item["StartMode"]) ?? "Unknown";
                using var key = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Services\IPBan");
                if (mode == "Auto" && Convert.ToInt32(key?.GetValue("DelayedAutostart", 0)) == 1) mode = "Delayed Automatic";
                string state = (Convert.ToString(item["State"]) ?? "Unknown").Replace(" ", "");
                return new(true, state, Convert.ToInt32(item["ProcessId"]), mode, raw, raw.Trim().Trim('"').Equals(Paths.Exe, StringComparison.OrdinalIgnoreCase));
            }
        }
        return new();
    }
    public async Task<FirewallInfo> FirewallAsync()
    {
        try
        {
            var json = await runner.PowerShellAsync("""
                $family='^IPBan_(GlobalWhitelist|GlobalBlacklist|Block)_[0-9]+$'
                $rules=@(Get-NetFirewallRule -PolicyStore ActiveStore | Where-Object { $_.DisplayName -match $family })
                $stored=@(Get-NetFirewallRule -PolicyStore PersistentStore | Where-Object { $_.DisplayName -match $family })
                $observations=@(foreach($r in $rules) {
                  $addressFilter=$r | Get-NetFirewallAddressFilter
                  $port=$r | Get-NetFirewallPortFilter
                  $app=$r | Get-NetFirewallApplicationFilter
                  $service=$r | Get-NetFirewallServiceFilter
                  $interface=$r | Get-NetFirewallInterfaceFilter
                  $interfaceType=$r | Get-NetFirewallInterfaceTypeFilter
                  # Narrow/custom scopes are not proof of complete protection; expose UNVERIFIED.
                  $scope=-not ([string]$r.Profile -ne 'Any' -or
                     [string]$port.Protocol -notin @('Any','256') -or [string]$port.LocalPort -ne 'Any' -or [string]$port.RemotePort -ne 'Any' -or
                     [string]$addressFilter.LocalAddress -ne 'Any' -or [string]$app.Program -ne 'Any' -or [string]$service.Service -ne 'Any' -or
                     [string]$interface.InterfaceAlias -ne 'Any' -or [string]$interfaceType.InterfaceType -ne 'Any')
                  [pscustomobject]@{DisplayName=[string]$r.DisplayName; Enabled=($r.Enabled -eq 'True'); Direction=[string]$r.Direction;
                    Action=[string]$r.Action; ScopeVerified=$scope; Addresses=@($addressFilter.RemoteAddress)}
                })
                $profiles=@(Get-NetFirewallProfile -PolicyStore ActiveStore)
                [pscustomobject]@{ Rules=$observations;
                  Enabled=($profiles.Count -gt 0 -and @($profiles | Where-Object {-not $_.Enabled}).Count -eq 0);
                  ScopeVerified=(@($stored | Where-Object { $_.Name -notin $rules.Name }).Count -eq 0);
                  InventoryBlocked=@(@($stored)+@($rules) | Where-Object {$_.DisplayName -match '^IPBan_Block_[0-9]+$'} | Get-NetFirewallAddressFilter | ForEach-Object {$_.RemoteAddress} | Select-Object -Unique) } | ConvertTo-Json -Depth 5 -Compress
                """);
            using var doc = JsonDocument.Parse(json); var root = doc.RootElement;
            string[] Read(string key) => root.GetProperty(key).EnumerateArray().Select(x => x.GetString() ?? "").Where(x => x.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
            var observations = JsonSerializer.Deserialize<FirewallRuleEvidence[]>(root.GetProperty("Rules").GetRawText()) ?? [];
            return FirewallRules.Observe(observations, root.GetProperty("Enabled").GetBoolean(),
                root.GetProperty("ScopeVerified").GetBoolean(), Read("InventoryBlocked"), DateTimeOffset.UtcNow);
        }
        catch (Exception ex) { return new(false, false, false, [], [], false, ex.GetType().Name); }
    }
    public ConfigDocument ReadEffectiveConfig() => ReadEffectiveConfig(Paths.Install);
    public static ConfigDocument ReadEffectiveConfig(string install)
    {
        var config = ConfigDocument.Parse(File.ReadAllText(Path.Combine(install, "ipban.config")));
        var path = Path.Combine(install, "ipban.override.config");
        if (Paths.Exists(path))
        {
            var xml = System.Xml.Linq.XDocument.Parse(File.ReadAllText(path));
            foreach (var entry in xml.Root?.Element("appSettings")?.Elements("add") ?? [])
                if ((string?)entry.Attribute("key") is { } key && (string?)entry.Attribute("value") is { } value) config.Set(key, value);
        }
        return config;
    }
    public async Task<Snapshot> ReadAsync(bool heavy, Snapshot? previous = null, IProgress<ProbeStage>? progress = null)
    {
        var s = await Task.Run(() =>
        {
            var value = new Snapshot { Firewall = previous?.Firewall ?? new(false, false, false, [], []), Telemetry = previous?.Telemetry ?? new(), Recent = previous?.Recent ?? [], LogSignals = previous?.LogSignals ?? [], Activity = previous?.Activity ?? new(), CurrentBans = previous?.CurrentBans ?? new() };
            try
            {
                progress?.Report(ProbeStage.Service);
                var service = Service();
                progress?.Report(ProbeStage.Config);
                bool folder = Paths.Exists(Paths.Install), exe = Paths.Exists(Paths.Exe), config = Paths.Exists(Paths.Config);
                string version = exe ? FileVersionInfo.GetVersionInfo(Paths.Exe).ProductVersion ?? "Unknown" : "—";
                bool validExe = exe && Versions.Parse(version) != null && IsPe(Paths.Exe);
                bool validConfig = false, profile = false; string[] white = [], black = [];
                if (config) { try { var c = ReadEffectiveConfig(); validConfig = true; profile = c.HasPolicy; white = c.Entries("Whitelist"); black = c.Entries("Blacklist"); value = value with { PolicyMismatchKeys = c.PolicyMismatchKeys }; } catch (System.Xml.XmlException) { } catch (InvalidDataException) { } }
                if (lastTransition != service.State) { lastTransition = service.State; transitionAt = DateTime.UtcNow; }
                bool hung = service.State is "StartPending" or "StopPending" && DateTime.UtcNow - transitionAt > TimeSpan.FromSeconds(45);
                bool processExists = Process.GetProcessesByName("DigitalRuby.IPBan").Aggregate(false, (found, p) => { using (p) return found || p.Id > 0; });
                var reboot = PendingRebootProbe.Read();
                value = value with { Service = service, Folder = folder, Executable = exe, ExecutableValid = validExe, Config = config, ConfigValid = validConfig, Sqlite = Paths.Exists(Path.Combine(Paths.Install, "ipban.sqlite")), Version = version, PolicyValid = profile, Whitelist = white, Blacklist = black, ProcessExists = processExists, ProcessIdentityValid = service.IdentityValid && service.State == "Running" && RunningProcessIdentity.Matches(service.Pid, Paths.Exe), Hung = hung, Reboot = reboot, InstallerActive = Paths.Exists(Path.Combine(Paths.Install, "IPBan.zip")) };
            }
            catch (Exception ex) { value = value with { Error = ex.GetType().Name }; }
            return value;
        });
        if (heavy)
        {
            progress?.Report(ProbeStage.Firewall);
            var firewall = await FirewallAsync();
            progress?.Report(ProbeStage.Telemetry);
            var more = await Task.Run(() => (Telemetry(), ReadLog(previous?.CurrentBans)));
            var native = more.Item2;
            var events = more.Item1.Activity.Events.Concat(native.Events).OrderByDescending(x => x.At).Take(80).ToArray();
            s = s with { Firewall = firewall, Telemetry = more.Item1.Diagnostics, Recent = native.Bans, LogSignals = native.Signals,
                CurrentBans = native.Current ?? previous?.CurrentBans ?? new(),
                Activity = more.Item1.Activity with { NativeComplete = native.Complete, NativeError = native.Error,
                    Events = events, NewBans = native.Complete ? native.Events.Count(x => x.Stage == ActivityStage.Ban && x.At >= DateTimeOffset.Now.AddHours(-1)) : null,
                    LastBan = native.Events.Where(x => x.Stage == ActivityStage.Ban).Select(x => (DateTimeOffset?)x.At).Max() } };
        }
        return s;
    }
    private static bool IsPe(string path)
    {
        using var stream = File.OpenRead(path); return stream.ReadByte() == 'M' && stream.ReadByte() == 'Z';
    }
    private static (Telemetry Diagnostics, ProtectionActivity Activity) Telemetry()
    {
        string count = "Unavailable", pid = "—", handles = "—", error = "";
        var sources = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var events = new List<ActivityEvidence>(); int n = 0; bool complete = false;
        string securityError = "";
        try
        {
            using var reader = new EventLogReader(new EventLogQuery("Security", PathType.LogName, "*[System[(EventID=4625) and TimeCreated[timediff(@SystemTime) <= 3600000]]]") { ReverseDirection = true });
            var timer = Stopwatch.StartNew();
            while (true)
            {
                using var record = reader.ReadEvent(TimeSpan.FromSeconds(2));
                if (record == null) { count = n.ToString(); complete = true; break; }
                n++;
                var xml = System.Xml.Linq.XDocument.Parse(record.ToXml());
                string? address = ActivityParser.SourceAddress(xml.Descendants().FirstOrDefault(x => x.Name.LocalName == "Data" && (string?)x.Attribute("Name") == "IpAddress")?.Value);
                if (address != null)
                {
                    sources.Add(address);
                    if (events.Count < 40 && record.TimeCreated is { } at) events.Add(new(new DateTimeOffset(at), address, ActivityStage.Attempt));
                }
                if (timer.Elapsed.TotalSeconds > 12 || n >= 100000) { count = $">= {n} (limit)"; break; }
            }
        }
        catch (Exception ex) { securityError = ex.GetType().Name; error = "Security: " + securityError; }
        try
        {
            using var search = new ManagementObjectSearcher("SELECT ProcessId FROM Win32_Service WHERE Name='TermService'");
            using var result = search.Get();
            foreach (ManagementObject item in result) { using (item) { int id = Convert.ToInt32(item["ProcessId"]); pid = id.ToString(); if (id > 0) { using var p = Process.GetProcessById(id); handles = p.HandleCount.ToString(); } } }
        }
        catch (Exception ex) { error += " TermService: " + ex.GetType().Name; }
        return (new(count, pid, handles, error), new() { ObservedAt = DateTimeOffset.UtcNow,
            FailedLogins = complete ? n : null, UniqueSources = complete ? sources.Count : null,
            SecurityComplete = complete, SecurityError = securityError, Events = events.ToArray() });
    }
    private static (BanRecord[] Bans, string[] Signals, ActivityEvidence[] Events, bool Complete, string Error, CurrentBanState? Current) ReadLog(CurrentBanState? previous)
    {
        try
        {
            var path = Path.Combine(Paths.Install, "logfile.txt"); if (!Paths.Exists(path)) return ([], ["logfile.txt отсутствует"], [], false, "UNAVAILABLE", null);
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            bool tail = stream.Length > 2_000_000; if (tail) stream.Seek(-2_000_000, SeekOrigin.End);
            using var reader = new StreamReader(stream); if (tail) reader.ReadLine();
            var lines = reader.ReadToEnd().Split('\n');
            var activity = lines.Select(ActivityParser.Parse).OfType<ActivityEvidence>().ToArray();
            // Rotated or tailed native logs cannot prove an exhaustive one-hour total.
            bool complete = !tail && activity.Any(x => x.At <= DateTimeOffset.Now.AddHours(-1));
            return (lines.Select(BanParser.Parse).OfType<BanRecord>().Where(x => x.Action == "BANNED").TakeLast(200).Reverse().ToArray(),
                lines.Where(l => l.Contains("ERROR", StringComparison.OrdinalIgnoreCase) || l.Contains("Exception", StringComparison.OrdinalIgnoreCase) || l.Contains("Firewall entries updated") || l.Contains("EventViewer", StringComparison.OrdinalIgnoreCase)).TakeLast(8).Select(l => BanParser.Redact(l.Trim())).ToArray(),
                activity, complete, tail ? "BOUNDED_TAIL" : "", CurrentBanParser.Read(lines, DateTimeOffset.Now, previous));
        }
        catch (Exception ex) { return ([], ["Log: " + ex.GetType().Name], [], false, ex.GetType().Name, null); }
    }
}
