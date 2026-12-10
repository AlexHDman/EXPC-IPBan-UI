using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace EXPC.IPBanManager.App;

// Presentation resources only. Never pass native log content, addresses or paths to this catalog.
public static class L
{
    private sealed record Translation(string ru, string en);
    private static readonly Dictionary<string, Translation> catalog = Read();
    private static string language = "ru";
    [ThreadStatic] private static string? renderLanguage;
    public static string Language => renderLanguage ?? language;
    public static IDisposable UseRenderLanguage(string value)
    {
        string? previous=renderLanguage;renderLanguage=value is "ru" or "en"?value:"en";
        return new RenderScope(()=>renderLanguage=previous);
    }
    private sealed class RenderScope(Action restore) : IDisposable { public void Dispose()=>restore(); }
    public static IEnumerable<string> Keys => catalog.Keys;
    public static void SetLanguage(string value) => language = value is "ru" or "en" ? value : "en";
    public static string Get(string key) => Language == "ru" ? catalog[key].ru : catalog[key].en;
    public static string Format(string key, params object[] arguments) => string.Format(CultureInfo.GetCultureInfo(Language), Get(key), arguments);
    public static string Display(string value)
    {
        if (catalog.ContainsKey("state." + value)) return Get("state." + value);
        if (value.Length > 2 && "✓●○—⚠✕".Contains(value[0]) && value[1] == ' ')
            return value[..2] + Display(value[2..]);
        // Re-render already captured presentation messages when the language changes.
        var entry = catalog.Values.FirstOrDefault(x => x.ru == value || x.en == value);
        return entry == null ? value : Language == "ru" ? entry.ru : entry.en;
    }
    public static string Message(string value)
    {
        value = Regex.Replace(value, @"(PROTECTION|RECOVERY)_VERIFY_FAILED\[([A-Z_,]*)\]", match =>
            Get(match.Groups[1].Value == "RECOVERY" ? "RecoveryVerifyFailed" : "ProtectionVerifyFailed") + string.Join("; ", match.Groups[2].Value.Split(',', StringSplitOptions.RemoveEmptyEntries)
                .Select(code => Get("verify." + code))));
        string exact = Display(value);
        if (exact != value) return exact;
        foreach (var item in catalog.Where(x => x.Key.StartsWith("MessageTemplate", StringComparison.Ordinal)))
            foreach (string template in new[] { item.Value.en, item.Value.ru })
            {
                string pattern = "^" + Regex.Escape(template).Replace("\\{0}", "(.*?)").Replace("\\{1}", "(.*?)") + "$";
                var match = Regex.Match(value, pattern, RegexOptions.Singleline | RegexOptions.CultureInvariant, TimeSpan.FromMilliseconds(100));
                if (match.Success) return Format(item.Key, match.Groups.Cast<Group>().Skip(1).Select(x => (object)x.Value).ToArray());
            }
        foreach (var item in catalog.Where(x => x.Key.StartsWith("LogPrefix", StringComparison.Ordinal) || x.Key.StartsWith("Backend", StringComparison.Ordinal)))
        {
            foreach (string prefix in new[] { item.Value.en, item.Value.ru })
                if (prefix.EndsWith(' ') && value.StartsWith(prefix, StringComparison.Ordinal))
                    return Get(item.Key) + Display(value[prefix.Length..]);
        }
        // Technical payloads, arbitrary paths and raw native records are intentionally untouched.
        return value;
    }
    private static Dictionary<string, Translation> Read()
    {
        using var stream = typeof(L).Assembly.GetManifestResourceStream("EXPC.Strings.json") ?? throw new InvalidOperationException("Missing localization resources.");
        return JsonSerializer.Deserialize<Dictionary<string, Translation>>(stream)!;
    }
}
