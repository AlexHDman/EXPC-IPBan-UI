using System.Net;
using System.Text.RegularExpressions;

namespace EXPC.IPBanManager.Core;

public enum FirewallCategory { Whitelist, PermanentBlacklist, DynamicBlocks }

// ActiveStore observations only. Scope includes profile, ports, local address, program,
// service and interface filters; PersistentStore inventory never proves effectiveness.
public sealed record FirewallRuleEvidence(string DisplayName, bool Enabled, string Direction,
    string Action, bool ScopeVerified, string[] Addresses);

public static class FirewallRules
{
    public static string Family(FirewallCategory category) => category switch
    {
        FirewallCategory.Whitelist => "IPBan_GlobalWhitelist_",
        FirewallCategory.PermanentBlacklist => "IPBan_GlobalBlacklist_",
        _ => "IPBan_Block_"
    };

    public static FirewallCategory? Category(string name)
    {
        foreach (var category in Enum.GetValues<FirewallCategory>())
            if (Regex.IsMatch(name, "^" + Family(category) + "[0-9]+$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)) return category;
        return null;
    }

    public static FirewallInfo Observe(IEnumerable<FirewallRuleEvidence> observations, bool enabled,
        bool inventoryScopeVerified, IEnumerable<string> dynamicInventory, DateTimeOffset observedAt)
    {
        var rules = observations.Where(r => Category(r.DisplayName) != null).ToArray();
        bool Effective(FirewallRuleEvidence r) => r.Enabled && r.ScopeVerified &&
            r.Direction.Equals("Inbound", StringComparison.OrdinalIgnoreCase) &&
            r.Action.Equals(Category(r.DisplayName) == FirewallCategory.Whitelist ? "Allow" : "Block", StringComparison.OrdinalIgnoreCase);
        var effective = rules.Where(Effective).ToArray();
        bool Has(FirewallCategory c) => effective.Any(r => Category(r.DisplayName) == c);
        string[] Addresses(FirewallCategory c) => AddressSet.Normalize(effective.Where(r => Category(r.DisplayName) == c).SelectMany(r => r.Addresses));
        var dynamic = Addresses(FirewallCategory.DynamicBlocks);
        var disabled = rules.Where(r => Category(r.DisplayName) == FirewallCategory.DynamicBlocks && !r.Enabled).ToArray();
        return new(true, Has(FirewallCategory.Whitelist), Has(FirewallCategory.DynamicBlocks), Addresses(FirewallCategory.Whitelist), dynamic, enabled,
            BlockRuleDisabled: AddressSet.Normalize(disabled.SelectMany(r => r.Addresses)).Any(x => !AddressCoverage.Covers(x, dynamic)) || disabled.Length > 0 && !Has(FirewallCategory.DynamicBlocks))
        {
            PermanentBlacklistRule = Has(FirewallCategory.PermanentBlacklist), PermanentBlocked = Addresses(FirewallCategory.PermanentBlacklist),
            ScopeVerified = inventoryScopeVerified,
            UnverifiedFamilies = rules.Where(r => r.Enabled && !r.ScopeVerified).Select(r => Category(r.DisplayName)!.Value).Distinct().ToArray(),
            InventoryBlocked = AddressSet.Normalize(dynamicInventory), ObservedAt = observedAt
        };
    }
}

public static class AddressSet
{
    public static string Normalize(string value)
    {
        value = value.Trim();
        if (ConfigDocument.IsIPv4(value)) return IPAddress.Parse(value).ToString();
        if (value.Contains(':') && IPAddress.TryParse(value, out var ip)) return ip.ToString();
        return value.ToLowerInvariant(); // Preserve CIDR/range expressions, never invent coverage.
    }
    public static string[] Normalize(IEnumerable<string> values) => values.Where(v => !string.IsNullOrWhiteSpace(v))
        .Select(Normalize).Distinct(StringComparer.OrdinalIgnoreCase).Order(StringComparer.OrdinalIgnoreCase).ToArray();
    public static bool IsAddress(string value) => ConfigDocument.IsIPv4(value) || value.Contains(':') && IPAddress.TryParse(value, out _);
}
