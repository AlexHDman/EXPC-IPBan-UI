using System.Net;
using System.Net.Sockets;
using System.Xml;
using System.Xml.Linq;

namespace EXPC.IPBanManager.Core;

public sealed class ConfigDocument
{
    private readonly XDocument document;
    private readonly XElement settings;
    public static readonly IReadOnlyDictionary<string, string> Policy = new Dictionary<string, string>
    {
        ["FailedLoginAttemptsBeforeBan"] = "6",
        ["BanTime"] = "01:00:00:00,07:00:00:00,30:00:00:00",
        ["MinimumTimeBetweenFailedLoginAttempts"] = "00:00:00:01",
        ["ClearFailedLoginsOnSuccessfulLogin"] = "true",
        ["ResetFailedLoginCountForUnbannedIPAddresses"] = "true"
    };
    private ConfigDocument(XDocument doc)
    {
        document = doc;
        if (doc.Root?.Name != "configuration") throw new InvalidDataException("Ожидался configuration.");
        settings = doc.Root.Element("appSettings") ?? throw new InvalidDataException("Отсутствует appSettings.");
        if (doc.Root.Elements("appSettings").Count() != 1 || settings.Elements("add").GroupBy(x => (string?)x.Attribute("key")).Any(g => g.Key == null || g.Count() > 1)) throw new InvalidDataException("Неоднозначные appSettings.");
    }
    public static ConfigDocument Parse(string xml)
    {
        using var reader = XmlReader.Create(new StringReader(xml), new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null });
        return new(XDocument.Load(reader, LoadOptions.PreserveWhitespace));
    }
    public string? Get(string key) => (string?)settings.Elements("add").SingleOrDefault(x => (string?)x.Attribute("key") == key)?.Attribute("value");
    public void Set(string key, string value)
    {
        var node = settings.Elements("add").SingleOrDefault(x => (string?)x.Attribute("key") == key);
        if (node == null) settings.Add(new XElement("add", new XAttribute("key", key), new XAttribute("value", value)));
        else node.SetAttributeValue("value", value);
    }
    public void ApplyPolicy() { foreach (var p in Policy) Set(p.Key, p.Value); }
    public bool HasPolicy => Policy.All(p => string.Equals(Get(p.Key), p.Value, StringComparison.OrdinalIgnoreCase));
    public string[] PolicyMismatchKeys => Policy.Where(p => !string.Equals(Get(p.Key), p.Value, StringComparison.OrdinalIgnoreCase)).Select(p => p.Key).ToArray();
    public string[] Entries(string key) => (Get(key) ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
    public bool AddWhitelist(string address)
    {
        if (!IsIPv4(address)) throw new ArgumentException("Введите IPv4 в формате a.b.c.d.");
        var current = Entries("Whitelist");
        if (current.Contains(address, StringComparer.OrdinalIgnoreCase)) return false;
        Set("Whitelist", string.Join(',', current.Append(address).Order(StringComparer.OrdinalIgnoreCase))); return true;
    }
    public bool RemoveWhitelist(string address)
    {
        var current = Entries("Whitelist");
        if (!current.Contains(address, StringComparer.OrdinalIgnoreCase)) return false;
        Set("Whitelist", string.Join(',', current.Where(x => !x.Equals(address, StringComparison.OrdinalIgnoreCase)))); return true;
    }
    public bool Blacklisted(string address)
    {
        foreach (var entry in Entries("Blacklist"))
        {
            if (entry == address) return true;
            var cidr = entry.Split('/');
            if (cidr.Length == 2 && IsIPv4(cidr[0]) && int.TryParse(cidr[1], out var bits) && bits is >= 0 and <= 32)
            {
                var mask = bits == 0 ? 0u : uint.MaxValue << (32 - bits);
                if ((Numeric(address) & mask) == (Numeric(cidr[0]) & mask)) return true;
            }
            else if (entry.Split('-') is [var first, var last] && IsIPv4(first.Trim()) && IsIPv4(last.Trim()))
            { if (Numeric(address) >= Numeric(first.Trim()) && Numeric(address) <= Numeric(last.Trim())) return true; }
            else if (!IsIPv4(entry)) throw new InvalidDataException("Blacklist содержит неподдерживаемое выражение. Проверьте его вручную перед Unban.");
        }
        return false;
    }
    private static uint Numeric(string ip) => IPAddress.Parse(ip).GetAddressBytes().Aggregate(0u, (a, b) => (a << 8) + b);
    public static bool IsIPv4(string value) => value.Split('.') is { Length: 4 } parts && parts.All(x => x.Length is >= 1 and <= 3 && x.All(c => c is >= '0' and <= '9') && (x.Length == 1 || x[0] != '0') && byte.TryParse(x, out _)) && IPAddress.TryParse(value, out var ip) && ip.AddressFamily == AddressFamily.InterNetwork;
    public string Serialize() => document.ToString(SaveOptions.DisableFormatting);
}
