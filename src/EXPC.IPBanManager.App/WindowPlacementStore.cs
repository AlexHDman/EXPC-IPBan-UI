using System.ComponentModel;
using System.IO;
using System.Runtime.InteropServices;
using System.Text.Json;
using EXPC.IPBanManager.Infrastructure.Windows;

namespace EXPC.IPBanManager.App;

public sealed record SavedWindowPlacement(int Left, int Top, int Right, int Bottom, bool Maximized)
{
    public bool IsValid => Left is > -100000 and < 100000 && Top is > -100000 and < 100000 &&
        Right is > -100000 and < 100000 && Bottom is > -100000 and < 100000 &&
        Right - Left is >= 200 and <= 32000 && Bottom - Top is >= 200 and <= 32000;
}

// Native workspace coordinates must be restored with SetWindowPlacement, not SetWindowPos.
// Windows relocates an off-screen placement when monitors/resolution have changed.
public static class WindowPlacementStore
{
    public static string DefaultPath => Path.Combine(Path.GetDirectoryName(UserPreferences.DefaultPath)!, "window.local.json");
    public static string LegacyPath => Path.Combine(Path.GetDirectoryName(UserPreferences.LegacyPath)!, "window.local.json");
    public static SavedWindowPlacement? LoadMigrating(string personalPath, string legacyPath)
    {
        if (File.Exists(personalPath) || !File.Exists(legacyPath)) return Load(personalPath);
        var value = Load(legacyPath);
        if (value != null) Save(personalPath, value);
        return value;
    }
    public static SavedWindowPlacement? Load(string path)
    {
        AssertPath(path);
        if (!File.Exists(path)) return null;
        var value = JsonSerializer.Deserialize<SavedWindowPlacement>(File.ReadAllText(path));
        if (value?.IsValid != true) throw new InvalidDataException("Invalid window placement.");
        return value;
    }
    public static void Save(string path, SavedWindowPlacement value)
    {
        if (!value.IsValid) throw new InvalidDataException("Invalid window placement.");
        AssertPath(path);
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        string temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try { File.WriteAllText(temporary, JsonSerializer.Serialize(value)); File.Move(temporary, path, true); }
        finally { if (File.Exists(temporary)) File.Delete(temporary); }
    }
    public static SavedWindowPlacement Capture(nint window)
    {
        var native = new Placement { Length = Marshal.SizeOf<Placement>() };
        if (!GetWindowPlacement(window, ref native)) throw new Win32Exception(Marshal.GetLastWin32Error());
        return new(native.Normal.Left, native.Normal.Top, native.Normal.Right, native.Normal.Bottom,
            native.Show == 3 || native.Show == 2 && (native.Flags & 2) != 0);
    }
    public static void Apply(nint window, SavedWindowPlacement value)
    {
        if (!value.IsValid) throw new InvalidDataException("Invalid window placement.");
        var native = new Placement { Length = Marshal.SizeOf<Placement>(), Show = value.Maximized ? 3 : 1,
            Minimum = new() { X = -1, Y = -1 }, Maximum = new() { X = -1, Y = -1 },
            Normal = new() { Left = value.Left, Top = value.Top, Right = value.Right, Bottom = value.Bottom } };
        if (!SetWindowPlacement(window, ref native)) throw new Win32Exception(Marshal.GetLastWin32Error());
    }
    private static void AssertPath(string path)
    {
        Paths.AssertOrdinaryDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        if (Paths.Exists(path) && (File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0)
            throw new IOException("Window placement reparse target is not permitted.");
    }
    [StructLayout(LayoutKind.Sequential)] private struct Point { public int X, Y; }
    [StructLayout(LayoutKind.Sequential)] private struct Rect { public int Left, Top, Right, Bottom; }
    [StructLayout(LayoutKind.Sequential)] private struct Placement
    { public int Length, Flags, Show; public Point Minimum, Maximum; public Rect Normal; }
    [DllImport("user32.dll", SetLastError = true)] [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetWindowPlacement(nint window, ref Placement placement);
    [DllImport("user32.dll", SetLastError = true)] [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetWindowPlacement(nint window, ref Placement placement);
}
