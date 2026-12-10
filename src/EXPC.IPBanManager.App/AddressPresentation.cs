using EXPC.IPBanManager.Core;

namespace EXPC.IPBanManager.App;

public sealed record AddressRow(string Address, string State, string Detail)
{
    public string Color => State.Contains('⚠') ? "#EABA60"
        : State.Contains('✓') || State.Contains('●') ? "#39E78C" : "#92ADB7";
}

// Local runtime display only. No persistence, logging, masking or mutation of the snapshot/preset.
public static class AddressPresentation
{
    public static AddressRow[] Whitelist(Snapshot snapshot, string[] preset)
    {
        var operational = Entries(snapshot.Whitelist);
        var personal = Entries(preset);
        var applied = Entries(snapshot.Firewall.Whitelist);
        bool canConfirmActive = snapshot.Error.Length == 0 && snapshot.ConfigValid
            && snapshot.Service.Exists && snapshot.Service.IdentityValid && snapshot.Service.State == "Running"
            && snapshot.Firewall.Readable && snapshot.Firewall.Error.Length == 0 && snapshot.Firewall.Enabled
            && snapshot.Firewall.ScopeVerified && ProtectionHealth.Enforcement(snapshot).State is not EnforcementState.Unverified
            && snapshot.Firewall.WhitelistRule;
        return operational.Concat(personal).Distinct(StringComparer.OrdinalIgnoreCase).Select(address =>
        {
            bool inConfig = operational.Contains(address, StringComparer.OrdinalIgnoreCase);
            bool inPreset = personal.Contains(address, StringComparer.OrdinalIgnoreCase);
            // Use the same bounded coverage proof as the health panel, without expanding networks.
            bool active = inConfig && canConfirmActive && AddressCoverage.Covers(address, applied);
            string origin = inPreset ? inConfig ? "★ ⚙" : "★" : "⚙";
            string state = origin + (active ? " ✓" : inConfig ? " ⚠" : " —");
            string detail = !inConfig ? L.Get("UI044")
                : active ? L.Get("UI045")
                : snapshot.Error.Length > 0 || !snapshot.ConfigValid ? L.Get("UI046")
                : !snapshot.Service.Exists || !snapshot.Service.IdentityValid || snapshot.Service.State != "Running" ? L.Get("UI047")
                : !snapshot.Firewall.Readable || snapshot.Firewall.Error.Length > 0 ? L.Get("UI048")
                : !snapshot.Firewall.Enabled ? L.Get("UI049")
                : L.Get("UI050");
            return new AddressRow(address, state, detail);
        }).ToArray();
    }

    public static AddressRow[] Blocked(Snapshot snapshot)
    {
        bool active = snapshot.Error.Length == 0 && snapshot.Firewall.Readable && snapshot.Firewall.Error.Length == 0
            && ProtectionHealth.Enforcement(snapshot).State == EnforcementState.Enforced;
        return Entries(CurrentBanState.VisibleAddresses(snapshot, DateTimeOffset.Now)).Select(address =>
        {
            // Probe supplies newest entries first. A historical duration is not a remaining-time estimate.
            var ban = snapshot.Recent.FirstOrDefault(entry => entry.Address.Equals(address, StringComparison.OrdinalIgnoreCase)
                && entry.Action.Equals("BANNED", StringComparison.OrdinalIgnoreCase) && !string.IsNullOrWhiteSpace(entry.Duration));
            return new AddressRow(address, active && AddressCoverage.Covers(address, snapshot.Firewall.Blocked) ? "●" : "⚠",
                snapshot.CurrentBans.Active(DateTimeOffset.Now).Any(b => b.Address == address) && !AddressCoverage.Covers(address, snapshot.Firewall.Blocked)
                    ? L.Get("issue.DYNAMIC_ENFORCEMENT_MISSING") : ban?.Duration ?? "—");
        }).ToArray();
    }

    private static string[] Entries(IEnumerable<string> values) => AddressSet.Normalize(values);
}
