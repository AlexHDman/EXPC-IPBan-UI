using EXPC.IPBanManager.Core;

namespace EXPC.IPBanManager.App;

public sealed record RecoveryOption(string Action, string Label, bool Enabled, string Reason, bool Danger = false);
public sealed record RecoveryAdvice(StatusText Summary, string RecommendationAction, string RecommendationLabel,
    string RecommendationReason, RecoveryOption[] Options);
public sealed record NextAction(string Page, string Label, string Reason);
public sealed record RecoveryBlockNotice(string Title, string Reason, string Status, string Next);

public static class RecoveryPresentation
{
    public static string SuccessMessage(string action) => L.Get(action == "repair" ? "RecoveryRepairCompleted" : "RecoveryReinstallCompleted");
    public static RecoveryBlockNotice? BlockNotice(Snapshot snapshot)
    {
        string reason = BlockedReason(snapshot);
        if (reason.Length == 0) return null;
        bool reboot = reason.StartsWith(L.Get("UI000"), StringComparison.Ordinal);
        return new(L.Get("UI001"), reboot ? L.Get("UI000") : reason,
            reboot ? "Pending reboot" : L.Get("UI002"),
            reboot ? L.Get("UI003") : L.Get("UI004"));
    }
    // Mirrors RecoveryWorkflow guards; these are presentation hints, never a replacement for backend validation.
    public static RecoveryAdvice Describe(Snapshot snapshot)
    {
        string blocked = BlockedReason(snapshot);
        bool healthy = snapshot.Classification == InstallationState.HEALTHY;
        bool absent = snapshot.Classification == InstallationState.NOT_INSTALLED;
        string repairReason = blocked.Length > 0 ? blocked
            : healthy ? L.Get("UI005")
            : absent ? L.Get("UI006")
            : snapshot.Hung ? L.Get("UI007")
            : !snapshot.ExecutableValid ? L.Get("UI008")
            : !snapshot.ConfigValid ? L.Get("UI009")
            : L.Get("UI010");
        bool repair = blocked.Length == 0 && !healthy && !absent && !snapshot.Hung
            && snapshot.ExecutableValid && snapshot.ConfigValid;
        bool reinstall = blocked.Length == 0 && !(snapshot.Config && !snapshot.ConfigValid);
        string reinstallReason = blocked.Length > 0 ? blocked
            : !reinstall ? L.Get("UI011")
            : L.Get("UI012");
        var options = new[]
        {
            new RecoveryOption("repair", "Repair", repair, repairReason),
            new RecoveryOption("reinstall", "Reinstall over", reinstall, reinstallReason),
            new RecoveryOption("force", "Force Reinstall", blocked.Length == 0,
                blocked.Length > 0 ? blocked : L.Get("UI013"), true)
        };
        if (blocked.Length > 0)
            return new(new(L.Get("UI014"), StatusTone.Warning), "", L.Get("UI015"), blocked, options);
        if (healthy)
            return new(new(L.Get("UI016"), StatusTone.Pass), "", L.Get("UI017"),
                L.Get("UI018"), options);
        if (absent)
            return new(new(L.Get("UI019"), StatusTone.Neutral), "", L.Get("UI020"),
                L.Get("UI021"), options);
        var recommended = repair ? options[0] : reinstall ? options[1] : options[2];
        return new(new("⚠ " + snapshot.Classification, StatusTone.Warning), recommended.Action, recommended.Label,
            recommended.Reason, options);
    }

    public static string BlockedReason(Snapshot snapshot)
    {
        if (!snapshot.Service.IdentityValid) return L.Get("UI022");
        if (snapshot.Classification == InstallationState.UNKNOWN) return L.Get("UI023");
        if (snapshot.InstallerActive) return L.Get("UI024");
        if (snapshot.PendingReboot) return L.Get("UI025");
        return "";
    }
}

public static class DashboardPresentation
{
    // One next action, selected from observed state. It only navigates; it never starts a mutation.
    public static NextAction NextAction(Snapshot snapshot, int presetCount = 0)
    {
        string blocked = RecoveryPresentation.BlockedReason(snapshot);
        if (blocked.Length > 0) return new("check", L.Get("UI026"), blocked);
        if (snapshot.Classification == InstallationState.NOT_INSTALLED)
            return new("install", L.Get("UI020"), L.Get("UI027"));
        if (snapshot.Classification != InstallationState.HEALTHY)
        {
            var recovery = RecoveryPresentation.Describe(snapshot);
            return new("recovery", L.Get("UI028"), L.Get("UI029") + recovery.RecommendationLabel + ".");
        }
        if (snapshot.Whitelist.Length == 0)
            return new("whitelist", presetCount > 0 ? L.Get("UI030") : L.Get("UI031"), L.Get("UI032"));
        if (!snapshot.PolicyValid)
            return new("profile", L.Get("UI033"), L.Get("UI034"));
        if (snapshot.Service.State == "Stopped")
            return new("service", L.Get("UI035"), L.Get("UI036"));
        if (snapshot.Service.State != "Running")
            return new("check", L.Get("UI037"), L.Get("UI038"));
        if (!snapshot.Firewall.Readable || snapshot.Firewall.Error.Length > 0 || !snapshot.Firewall.Enabled)
            return new("check", L.Get("UI039"), L.Get("UI040"));
        if (!snapshot.Protected && snapshot.Overall != "READY")
            return new("check", L.Get("UI041"), L.Get("UI042"));
        return new("check", L.Get("UI026"), L.Get("UI043"));
    }
}
