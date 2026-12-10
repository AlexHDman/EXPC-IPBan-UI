namespace EXPC.IPBanManager.Core;

public enum EnforcementState { Unverified, Degraded, Ready, Enforced }
public sealed record ProtectionIssue(string Code, string Page)
{
    public string Section => Code == "PROFILE_INACTIVE" ? "policy" : Page == "system" ? "service" :
        Page == "maintenance" ? "recovery" : "check";
}
public sealed record EnforcementResult(EnforcementState State, string Reason, int? ActiveBlocks);

public static class PageMap
{
    public static readonly string[] Pages = ["home", "install", "protection", "whitelist", "blocked", "maintenance", "system"];
    public static string Canonical(string page) => page switch
    {
        "check" or "profile" => "protection",
        "update" or "recovery" => "maintenance",
        "service" or "settings" => "system",
        "recent" => "blocked",
        _ => page
    };
}

public static class ProtectionHealth
{
    public static EnforcementResult Enforcement(Snapshot s, DateTimeOffset? now = null)
    {
        var f = s.Firewall;
        if (!f.Readable || f.Error.Length > 0) return new(EnforcementState.Unverified, "FIREWALL_UNREADABLE", null);
        if (f.ObservedAt.HasValue && (now ?? DateTimeOffset.UtcNow) - f.ObservedAt > TimeSpan.FromSeconds(65))
            return new(EnforcementState.Unverified, "EVIDENCE_STALE", null);
        if (!f.Enabled) return new(EnforcementState.Degraded, "FIREWALL_DISABLED", null);
        if (!f.ScopeVerified) return new(EnforcementState.Unverified, "RULE_SCOPE_UNVERIFIED", null);
        var at = now ?? DateTimeOffset.UtcNow;
        var temporary = s.CurrentBans.Active(at);
        if (temporary.Length > 0 && s.CurrentBans.Stale(at)) return new(EnforcementState.Unverified, "BAN_EVIDENCE_STALE", null);
        bool required = temporary.Length > 0 || f.Blocked.Length > 0 || f.InventoryBlocked.Length > 0;
        if (required && f.BlockRuleDisabled) return new(EnforcementState.Degraded, "DYNAMIC_RULE_DISABLED", null);
        var dynamic = BlockCoverage.Compare(s, FirewallCategory.DynamicBlocks, at);
        var permanent = BlockCoverage.Compare(s, FirewallCategory.PermanentBlacklist, at);
        var trusted = BlockCoverage.Compare(s, FirewallCategory.Whitelist, at);
        foreach (var delta in new[] { dynamic, permanent, trusted })
        {
            if (delta.CoverageComplete == null) return new(EnforcementState.Unverified, delta.Reason, null);
            if (delta.CoverageComplete == false) return new(EnforcementState.Degraded, delta.Category switch {
                FirewallCategory.DynamicBlocks => "DYNAMIC_ENFORCEMENT_MISSING",
                FirewallCategory.PermanentBlacklist => "PERMANENT_BLACKLIST_MISMATCH",
                _ => "TRUSTED_LIST_MISMATCH" }, null);
        }
        if (f.Blocked.Length > 0 && !f.BlockRule) return new(EnforcementState.Degraded, "DYNAMIC_ENFORCEMENT_MISSING", null);
        // Rules may contain ranges/CIDR. A range is not one blocked address: do not fabricate a count.
        int? count = dynamic.EffectiveCount;
        bool enforced = f.Blocked.Length > 0 || permanent.Effective is { Length: > 0 };
        return new(enforced ? EnforcementState.Enforced : EnforcementState.Ready,
            enforced ? "ENFORCEMENT_CONFIRMED" : "NO_CURRENT_BLOCKS", count);
    }

    public static ProtectionIssue[] Issues(Snapshot s, DateTimeOffset? now = null)
    {
        var issues = new List<ProtectionIssue>();
        if (s.PendingReboot) issues.Add(new("REBOOT_REQUIRED", "maintenance"));
        if (s.InstallerActive) issues.Add(new("INSTALLER_ACTIVE", "maintenance"));
        if (s.Error.Length > 0) issues.Add(new("PROBE_ERROR", "protection"));
        if (s.Classification == InstallationState.NOT_INSTALLED) { issues.Add(new("NOT_INSTALLED", "install")); return issues.ToArray(); }
        if (s.Config && !s.ConfigValid) issues.Add(new("CONFIG_INVALID", "protection"));
        if (s.Classification != InstallationState.HEALTHY) issues.Add(new("RECOVERY_REQUIRED", "maintenance"));
        if (s.Service.State != "Running") issues.Add(new("SERVICE_STOPPED", "system"));
        else if (!s.Service.IdentityValid || !s.ProcessExists || !s.ProcessIdentityValid) issues.Add(new("PROCESS_IDENTITY_INVALID", "protection"));
        if (!s.PolicyValid) issues.Add(new("PROFILE_INACTIVE", "protection"));
        var enforcement = Enforcement(s, now);
        if (enforcement.State is EnforcementState.Unverified or EnforcementState.Degraded) issues.Add(new(enforcement.Reason, "protection"));
        return issues.Distinct().ToArray();
    }

    public static string Overall(Snapshot s, DateTimeOffset? now = null)
    {
        if (s.Classification == InstallationState.NOT_INSTALLED) return "NOT INSTALLED";
        if (Issues(s, now).Length > 0) return s.Classification is not (InstallationState.HEALTHY or InstallationState.UNKNOWN) ? "BROKEN" : "ATTENTION";
        return Enforcement(s, now).State == EnforcementState.Enforced ? "PROTECTED" : "READY";
    }
}
