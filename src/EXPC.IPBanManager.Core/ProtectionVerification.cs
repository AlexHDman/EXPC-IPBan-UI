namespace EXPC.IPBanManager.Core;

public static class ProtectionVerification
{
    public static string[] RecoveryFailures(Snapshot s, bool policy, IEnumerable<string> expectedWhitelist, IEnumerable<string> expectedBlacklist)
    {
        // The existing config predicate with policy=false has no Firewall dependency.
        // Still verify the recovered profile, delayed startup and preservation of both lists.
        var failures = OperationFailures(s, false, expectedWhitelist).ToList();
        if (policy && !s.PolicyValid && !failures.Contains("PROFILE")) failures.Add("PROFILE");
        if (s.Service.Startup != "Delayed Automatic") failures.Add("STARTUP");
        if (!expectedBlacklist.All(ip => s.Blacklist.Contains(ip, StringComparer.OrdinalIgnoreCase))) failures.Add("BLACKLIST_CONFIG");
        return failures.ToArray();
    }

    // Config transactions verify their own postconditions. An unobserved or degraded
    // enforcement state is reported independently and must not rewrite a committed result.
    public static string[] OperationFailures(Snapshot s, bool policy, IEnumerable<string> expectedWhitelist)
    {
        var failures = new List<string>();
        if (s.Classification != InstallationState.HEALTHY) failures.Add("INSTALLATION");
        if (!s.ConfigValid || policy && !s.PolicyValid) failures.Add("PROFILE");
        if (!s.Service.Exists || s.Service.State != "Running") failures.Add("SERVICE");
        if (!s.Service.IdentityValid || !s.ProcessExists || !s.ProcessIdentityValid) failures.Add("PROCESS_IDENTITY");
        if (policy && (!s.Firewall.Readable || s.Firewall.Error.Length > 0)) failures.Add("FIREWALL_READ");
        if (!expectedWhitelist.All(w => s.Whitelist.Contains(w, StringComparer.OrdinalIgnoreCase))) failures.Add("TRUSTED_CONFIG");
        return failures.ToArray();
    }

    public static string[] Failures(Snapshot s, bool policy, IEnumerable<string> expectedWhitelist, bool requireDelayedStart = true)
    {
        var failures = new List<string>();
        if (s.Classification != InstallationState.HEALTHY) failures.Add("INSTALLATION");
        if (!s.ConfigValid || policy && !s.PolicyValid) failures.Add("PROFILE");
        if (!s.Service.Exists || s.Service.State != "Running") failures.Add("SERVICE");
        if (!s.Service.IdentityValid || !s.ProcessExists || !s.ProcessIdentityValid) failures.Add("PROCESS_IDENTITY");
        if (requireDelayedStart && s.Service.Startup != "Delayed Automatic") failures.Add("STARTUP");
        if (!s.Firewall.Readable || s.Firewall.Error.Length > 0) failures.Add("FIREWALL_READ");
        if (!s.Firewall.Enabled) failures.Add("FIREWALL_DISABLED");
        if (!s.Firewall.ScopeVerified) failures.Add("FIREWALL_SCOPE");
        if (s.Firewall.ObservedAt.HasValue && DateTimeOffset.UtcNow - s.Firewall.ObservedAt > TimeSpan.FromSeconds(65)) failures.Add("FIREWALL_STALE");
        var permanent = BlockCoverage.Compare(s, FirewallCategory.PermanentBlacklist);
        if (permanent.CoverageComplete == false) failures.Add("BLACKLIST_FIREWALL");
        var enforcement = ProtectionHealth.Enforcement(s);
        if (enforcement.Reason == "DYNAMIC_RULE_DISABLED") failures.Add("BLOCK_DISABLED");
        if (enforcement.Reason is "DYNAMIC_ENFORCEMENT_MISSING" or "PERMANENT_BLACKLIST_MISMATCH") failures.Add("BLOCK_MISSING");
        if (enforcement.Reason == "RULE_SCOPE_UNVERIFIED" && !failures.Contains("FIREWALL_SCOPE")) failures.Add("FIREWALL_SCOPE");
        if (enforcement.Reason == "BAN_EVIDENCE_STALE") failures.Add("BAN_EVIDENCE_STALE");
        if (!expectedWhitelist.All(w => s.Whitelist.Contains(w, StringComparer.OrdinalIgnoreCase))) failures.Add("TRUSTED_CONFIG");
        // No trusted entries => no allow-rule is required. Existing entries still require
        // complete enabled-rule coverage; an absent/partial allow-rule must not be ignored.
        var trusted = BlockCoverage.Compare(s, FirewallCategory.Whitelist);
        if (trusted.CoverageComplete == false) failures.Add("TRUSTED_FIREWALL");
        return failures.ToArray();
    }
}
