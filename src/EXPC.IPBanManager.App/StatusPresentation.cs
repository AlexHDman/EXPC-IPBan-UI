using EXPC.IPBanManager.Core;
using System.Text.RegularExpressions;

namespace EXPC.IPBanManager.App;

public enum StatusTone { Value, Pass, Active, Neutral, Warning, Error }

public sealed record StatusText(string Text, StatusTone Tone = StatusTone.Value)
{
    public string Color => Tone switch
    {
        StatusTone.Pass or StatusTone.Active => "#39E78C",
        StatusTone.Neutral => "#92ADB7",
        StatusTone.Warning => "#EABA60",
        StatusTone.Error => "#D77780",
        _ => "#E5F3F5"
    };
    public static implicit operator StatusText(string value) => new(value);
}

// Presentation only: consumes the existing snapshot without changing classification or policy.
public static class StatusPresentation
{
    public const string RawPrefix = "Detailed diagnostics: ";
    private static StatusText Pass(string text = "") => new("✓" + (text.Length == 0 ? "" : " " + text), StatusTone.Pass);
    private static StatusText Neutral(string text = "") => new("—" + (text.Length == 0 ? "" : " " + text), StatusTone.Neutral);
    private static StatusText Warning(string text) => new("⚠ " + text, StatusTone.Warning);
    private static StatusText Error(string text = "") => new("✕" + (text.Length == 0 ? "" : " " + text), StatusTone.Error);

    public static StatusText Service(Snapshot s)
    {
        if (s.Error.Length > 0) return Error("UNKNOWN");
        if (s.Service.Exists && !s.Service.IdentityValid) return Error("PATH MISMATCH");
        if (!s.Service.Exists) return Neutral("ABSENT");
        return s.Service.State switch
        {
            "Running" => new("● RUNNING", StatusTone.Active),
            "Stopped" => new("○ STOPPED", StatusTone.Neutral),
            "StartPending" => Warning("STARTING"),
            "StopPending" => Warning("STOPPING"),
            "Paused" => Warning("PAUSED"),
            _ => Warning("UNKNOWN")
        };
    }

    public static StatusText Installation(Snapshot s) => s.Classification switch
    {
        InstallationState.HEALTHY => Pass("HEALTHY"),
        InstallationState.NOT_INSTALLED => Neutral("NOT INSTALLED"),
        InstallationState.UNKNOWN => Warning("UNKNOWN"),
        _ => Error(s.Classification.ToString())
    };

    public static StatusText Overall(Snapshot s) => s.Overall switch
    {
        "PROTECTED" => Pass("PROTECTED"),
        "READY" => new(L.Get("ReadyBadge"), StatusTone.Value),
        "NOT INSTALLED" => Neutral("NOT INSTALLED"),
        "BROKEN" => Error("BROKEN"),
        _ => Warning("ATTENTION")
    };

    private static StatusText RequiredFile(Snapshot s, bool present)
    {
        if (s.Error.Length > 0) return Neutral("UNKNOWN");
        if (present) return Pass();
        return s.Classification == InstallationState.NOT_INSTALLED ? Neutral() : Error("MISSING");
    }
    public static StatusText Folder(Snapshot s) => RequiredFile(s, s.Folder);
    public static StatusText ConfigFile(Snapshot s) => RequiredFile(s, s.Config);
    public static StatusText Executable(Snapshot s) => s.Error.Length == 0 && s.Executable && !s.ExecutableValid ? Error("INVALID") : RequiredFile(s, s.Executable);
    public static StatusText Config(Snapshot s) => s.Error.Length == 0 && s.Config ? s.ConfigValid ? Pass() : Error("INVALID XML") : RequiredFile(s, s.Config);
    public static StatusText Sqlite(Snapshot s) => s.Sqlite ? Pass() : Neutral();

    public static StatusText Policy(Snapshot s)
    {
        if (s.Error.Length > 0 || s.Config && !s.ConfigValid) return Warning("ATTENTION");
        // PolicyValid=false alone does not prove invalid data: custom/unconfigured profiles are normal.
        return s.PolicyValid ? Pass("ACTIVE") : Neutral("NOT CONFIGURED");
    }

    public static StatusText Firewall(Snapshot s) => !s.Firewall.Readable || s.Firewall.Error.Length > 0
        ? Error("UNREADABLE") : s.Firewall.Enabled ? Pass("ENABLED") : Warning("DISABLED");

    public static StatusText WhitelistRule(Snapshot s)
    {
        if (!s.Firewall.Readable || s.Firewall.Error.Length > 0) return Neutral("UNKNOWN");
        if (s.Firewall.WhitelistRule && BlockCoverage.Compare(s, FirewallCategory.Whitelist).CoverageComplete == true) return Pass();
        bool required = s.Service.Exists && s.Service.State == "Running" && s.Whitelist.Length > 0;
        return required ? Warning("REQUIRED") : Neutral();
    }

    public static StatusText BlockRule(Snapshot s)
    {
        if (!s.Firewall.Readable || s.Firewall.Error.Length > 0) return Neutral("UNKNOWN");
        var state = ProtectionHealth.Enforcement(s);
        if (state.Reason == "DYNAMIC_RULE_DISABLED") return Warning("DISABLED");
        if (state.Reason == "DYNAMIC_ENFORCEMENT_MISSING") return Warning(L.Get("issue.DYNAMIC_ENFORCEMENT_MISSING"));
        if (s.Firewall.BlockRule) return Pass();
        // Historical log entries are not proof of active bans.
        return s.Firewall.Blocked.Length > 0 ? Warning("CHECK") : Neutral();
    }
    public static StatusText Reboot(Snapshot s) => s.PendingReboot ? Warning("REQUIRED")
        : s.Reboot.Classification == RebootClassification.Soft ? Warning(L.Get("RebootAdvisory")) : Neutral();
    public static StatusText Installer(Snapshot s) => s.InstallerActive ? Warning("ACTIVE") : Neutral();
    public static StatusText ProbeError(Snapshot s) => s.Error.Length == 0 ? Neutral() : Error("CHECK LOG");

    public static (string Key, StatusText Value)[] Diagnostics(Snapshot s) =>
    [
        ("Installation", Installation(s)), ("Service", Service(s)),
        ("Folder", Folder(s)), ("EXE", Executable(s)), ("Config / XML", Config(s)),
        ("SQLite", Sqlite(s)), ("Version", s.Version), ("6-24-30", Policy(s)),
        ("Whitelist / Blacklist", $"{s.Whitelist.Length} / {s.Blacklist.Length}"),
        ("Firewall", Firewall(s)), ("Whitelist rule", WhitelistRule(s)), ("Block rule", BlockRule(s)),
        ("Reboot", Reboot(s)), ("Installer", Installer(s)), ("Probe", ProbeError(s))
    ];

    public static string RawDiagnostics(Snapshot s) => RawPrefix +
        $"ServiceExists={s.Service.Exists}; Service={s.Service.State}; PID={s.Service.Pid}; ProcessExists={s.ProcessExists}; IdentityValid={s.Service.IdentityValid}; ProcessIdentityValid={s.ProcessIdentityValid}; " +
        $"Folder={s.Folder}; Executable={s.Executable}; ExecutableValid={s.ExecutableValid}; Config={s.Config}; ConfigValid={s.ConfigValid}; SQLite={s.Sqlite}; " +
        $"PolicyValid={s.PolicyValid}; FirewallReadable={s.Firewall.Readable}; FirewallEnabled={s.Firewall.Enabled}; WhitelistRule={s.Firewall.WhitelistRule}; PermanentBlacklistRule={s.Firewall.PermanentBlacklistRule}; BlockRule={s.Firewall.BlockRule}; BlockRuleDisabled={s.Firewall.BlockRuleDisabled}; " +
        $"PendingReboot={s.PendingReboot}; {s.Reboot.Diagnostics}; InstallerActive={s.InstallerActive}; ProbeError={s.Error}";

    public static string UserMessage(string message)
    {
        // Backend error/result payloads retain raw evidence in the file log, not in normal GUI text.
        var display = Regex.Replace(message, @"\b(Profile|FirewallReadable|ProcessExists|IdentityValid)=(True|False)\b", match => (match.Groups[1].Value, match.Groups[2].Value) switch
        {
            ("Profile", "True") => "6-24-30: ACTIVE",
            ("Profile", _) => L.Get("UI300"),
            ("FirewallReadable", "True") => L.Get("UI301"),
            ("FirewallReadable", _) => L.Get("UI302"),
            ("ProcessExists", "True") => L.Get("UI303"),
            ("ProcessExists", _) => L.Get("UI304"),
            ("IdentityValid", "True") => L.Get("UI305"),
            _ => L.Get("UI306")
        });
        return Regex.IsMatch(display, @"\b(?:True|False)\b", RegexOptions.IgnoreCase)
            ? L.Get("UI307") : display;
    }
}
