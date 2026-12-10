using System.Globalization;
using System.IO;
using System.Text.Json;
using Microsoft.Win32;

namespace EXPC.IPBanManager.App;

public sealed record UserPreferences(string Language, bool ReducedMotion = false)
{
    public static string DefaultPath => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "EXPC", "IPBanManager", "settings.local.json");
    public static string LegacyPath => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "EXPC", "IPBanManager", "settings.local.json");
    public static UserPreferences LoadMigrating(string personalPath, string legacyPath)
    {
        if (File.Exists(personalPath) || !File.Exists(legacyPath)) return Load(personalPath);
        var value = Load(legacyPath); value.Save(personalPath); return value;
    }
    public static UserPreferences Default => new(CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "ru" ? "ru" : "en");
    public static UserPreferences Load(string path)
    {
        AssertPath(path);
        if (!File.Exists(path)) return Default;
        var value = JsonSerializer.Deserialize<UserPreferences>(File.ReadAllText(path)) ?? throw new InvalidDataException("Invalid application preferences.");
        if (value.Language is not ("ru" or "en")) throw new InvalidDataException("Unsupported application language.");
        return value;
    }
    public void Save(string path)
    {
        string full = Path.GetFullPath(path);
        AssertPath(full);
        Directory.CreateDirectory(Path.GetDirectoryName(full)!);
        string temporary = full + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            File.WriteAllText(temporary, JsonSerializer.Serialize(this, new JsonSerializerOptions { WriteIndented = true }));
            File.Move(temporary, full, true);
        }
        finally { if (File.Exists(temporary)) File.Delete(temporary); }
    }
    private static void AssertPath(string path)
    {
        string full = Path.GetFullPath(path);
        Infrastructure.Windows.Paths.AssertOrdinaryDirectory(Path.GetDirectoryName(full)!);
        if (Infrastructure.Windows.Paths.Exists(full) && (File.GetAttributes(full) & FileAttributes.ReparsePoint) != 0)
            throw new IOException("Preferences reparse target is not permitted.");
    }
}

public static class WindowsDisplay
{
    public static string Read()
    {
        using var key = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion");
        string Value(string name) => key?.GetValue(name)?.ToString() ?? "";
        return Format(Value("ProductName"), Value("EditionID"), Value("DisplayVersion"), Value("CurrentBuildNumber"), Value("UBR"));
    }
    public static string Format(string product, string edition, string displayVersion, string build, string revision)
    {
        // ProductName can still report Windows 10 on Windows 11; build is authoritative.
        bool client = !product.Contains("Server", StringComparison.OrdinalIgnoreCase);
        string family = client && int.TryParse(build, out int number) && number >= 22000 ? "Windows 11" :
            client && int.TryParse(build, out number) && number >= 10240 ? "Windows 10" : product;
        string name = edition switch { "Professional" => "Pro", "Core" => "Home", _ => edition };
        if (family.Length == 0) family = "Windows";
        return string.Join(" • ", new[] { family + (client && name.Length > 0 ? " " + name : ""), displayVersion,
            build.Length > 0 ? "Build " + build + (revision.Length > 0 ? "." + revision : "") : "" }.Where(x => x.Length > 0));
    }
}
