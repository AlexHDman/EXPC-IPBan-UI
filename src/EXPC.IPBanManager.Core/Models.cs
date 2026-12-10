namespace EXPC.IPBanManager.Core;

public enum InstallationState { HEALTHY, NOT_INSTALLED, PARTIAL_INSTALL, ORPHAN_SERVICE, ORPHAN_FILES, HUNG_SERVICE, BROKEN_CONFIG, BROKEN_EXECUTABLE, UNKNOWN }
public enum RecoveryMode { Repair, ReinstallOver, ForceReinstall }
public record ServiceInfo(bool Exists = false, string State = "Absent", int Pid = 0, string Startup = "—", string ImagePath = "", bool IdentityValid = true);
public record FirewallInfo(bool Readable, bool WhitelistRule, bool BlockRule, string[] Whitelist, string[] Blocked, bool Enabled = false, string Error = "", bool BlockRuleDisabled = false)
{
    public DateTimeOffset? ObservedAt { get; init; }
    public bool ScopeVerified { get; init; } = true;
    public FirewallCategory[] UnverifiedFamilies { get; init; } = [];
    public string[] InventoryBlocked { get; init; } = [];
    public bool PermanentBlacklistRule { get; init; }
    public string[] PermanentBlocked { get; init; } = [];
}
public record BanRecord(string Timestamp, string Address, string Count, string Duration, string Action);
public record Telemetry(string Failed4625 = "—", string TermPid = "—", string Handles = "—", string Error = "");
public record Snapshot
{
    public ServiceInfo Service { get; init; } = new();
    public bool Folder { get; init; }
    public bool Executable { get; init; }
    public bool ExecutableValid { get; init; }
    public bool Config { get; init; }
    public bool ConfigValid { get; init; }
    public bool Sqlite { get; init; }
    public bool ProcessExists { get; init; }
    public bool ProcessIdentityValid { get; init; }
    public bool Hung { get; init; }
    private readonly bool legacyPendingReboot;
    public PendingRebootEvidence Reboot { get; init; } = new();
    // Preserve old callers/fixtures that supply an authoritative flag. The Windows detector
    // supplies structured evidence; PFRO-only no longer becomes a hard global reboot state.
    public bool PendingReboot { get => legacyPendingReboot || Reboot.BlocksIPBanFileMutation; init => legacyPendingReboot = value; }
    public bool InstallerActive { get; init; }
    public string Version { get; init; } = "—";
    public string DisplayVersion => Versions.Display(Version);
    public bool PolicyValid { get; init; }
    public string[] PolicyMismatchKeys { get; init; } = [];
    public string[] Whitelist { get; init; } = [];
    public string[] Blacklist { get; init; } = [];
    public string Error { get; init; } = "";
    public FirewallInfo Firewall { get; init; } = new(false, false, false, [], []);
    public Telemetry Telemetry { get; init; } = new();
    public BanRecord[] Recent { get; init; } = [];
    public string[] LogSignals { get; init; } = [];
    public ProtectionActivity Activity { get; init; } = new();
    public CurrentBanState CurrentBans { get; init; } = new();
    public InstallationState Classification => RecoveryClassifier.Classify(this);
    public bool Protected => ProtectionHealth.Overall(this) == "PROTECTED";
    public string Overall => ProtectionHealth.Overall(this);
}
public static class RecoveryClassifier
{
    public static InstallationState Classify(Snapshot s)
    {
        if (s.Error.Length > 0 || !s.Service.IdentityValid) return InstallationState.UNKNOWN;
        if (s.Hung) return InstallationState.HUNG_SERVICE;
        if (!s.Service.Exists && !s.Folder && !s.ProcessExists) return InstallationState.NOT_INSTALLED;
        if (s.Config && !s.ConfigValid) return InstallationState.BROKEN_CONFIG;
        if (s.Service.Exists && !s.Executable) return InstallationState.ORPHAN_SERVICE;
        if (s.Executable && !s.ExecutableValid) return InstallationState.BROKEN_EXECUTABLE;
        if (!s.Service.Exists && s.Folder) return InstallationState.ORPHAN_FILES;
        if (s.Service.Exists && s.Folder && s.ExecutableValid && s.ConfigValid) return InstallationState.HEALTHY;
        if (s.Folder || s.Service.Exists) return InstallationState.PARTIAL_INSTALL;
        return InstallationState.UNKNOWN;
    }
}
public record BackupFile(string Name, long Bytes, string SHA256);
public record BackupManifest(DateTimeOffset Timestamp, string ComputerName, string Operation, string Version, string ServiceState, bool Quiescent, BackupFile[] Files);
public record BackupResult(string Directory, BackupManifest Manifest);
public record ReleaseInfo(string Version, DateTimeOffset Published);
public record OperationResult(bool Success, string Message, string? RetainedDirectory = null);
public record LogEntry(string Time, string Level, string Message);
