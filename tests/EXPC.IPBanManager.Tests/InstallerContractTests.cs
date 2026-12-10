using Xunit;

namespace EXPC.IPBanManager.Tests;

public sealed class InstallerContractTests
{
    private static string Source()
    {
        var root = new DirectoryInfo(AppContext.BaseDirectory);
        while (root != null && !File.Exists(Path.Combine(root.FullName, "EXPC-IPBan.sln"))) root = root.Parent;
        return File.ReadAllText(Path.Combine(root!.FullName, "tools", "installer", "EXPC-IPBan-Manager.iss"));
    }
    [Fact]
    public void WindowsPackageAndUninstallerNeverRunIPBanOrDeleteRuntimeData()
    {
        string source = Source();
        foreach (string prohibited in new[] { "[Run]", "[UninstallRun]", "[UninstallDelete]", "[InstallDelete]", "DelTree(", "DeleteFile(", "Remove-NetFirewallRule", "sc.exe" })
            Assert.DoesNotContain(prohibited, source, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("DefaultDirName={localappdata}\\Programs\\EXPC\\IPBan Manager", source);
        Assert.Contains("AppMutex=Global\\EXPC.IPBanManager.GUI", source);
        Assert.DoesNotContain("Tasks: desktopicon", source);
        Assert.Contains("PrepareToInstall", source);
        Assert.Contains("GetFileAttributesW@kernel32.dll", source);
    }
    [Fact]
    public void RegistrationAndShortcutsAreOnlyForCurrentElevatedAdministrator()
    {
        string source = Source();
        Assert.Contains("PrivilegesRequired=lowest", source);
        Assert.Contains("PrivilegesRequiredOverridesAllowed=\r\n", source.Replace("\r\n", "\n").Replace("\n", "\r\n"));
        Assert.Contains("if not IsAdmin or IsAdminInstallMode", source);
        Assert.Contains("UsePreviousAppDir=no", source);
        string icons = source.Split("[Icons]")[1].Split("[CustomMessages]")[0];
        Assert.Contains("{userprograms}", icons); Assert.Contains("{userdesktop}", icons);
        foreach (string forbidden in new[] { "{common", "{autodesktop}", "{group}", "RunOnce", "CurrentVersion\\Run" }) Assert.DoesNotContain(forbidden, icons);
    }
    [Fact]
    public void LegacyMigrationIsHashBoundCanonicalAndOnlyAfterNewPayload()
    {
        string source = Source();
        Assert.Contains("CurStep <> ssPostInstall", source);
        Assert.Contains("if not VerifyLegacy() then Exit", source);
        Assert.Contains("KnownLegacyHash(Version, GetSHA256OfFile", source);
        Assert.Contains("if CompareText(UninstallCommand, ExpectedCommand) <> 0 then Exit", source);
        var execLines = source.Split('\n').Where(x => x.Contains("Exec(", StringComparison.Ordinal)).ToArray();
        Assert.Single(execLines); Assert.Contains("Exec(LegacyDirectory() + '\\unins000.exe'", execLines[0]);
        Assert.DoesNotContain("Exec(UninstallCommand", source);
        Assert.Contains("if MigrationFailed then Result := 10", source);
        Assert.Contains("RegKeyExists(HKLM32, LegacyKey) then Exit", source);
        Assert.Contains("OrdinaryPath(LegacyDirectory()", source);
        Assert.DoesNotContain("RegDelete", source);
    }
    [Fact]
    public void PayloadIsOnlyVerifiedPortableAndLicenseNotices()
    {
        string[] payload = Source().Split('\n').Where(x => x.StartsWith("Source:", StringComparison.Ordinal)).ToArray();
        Assert.Equal(2, payload.Length);
        Assert.Contains("{#PortableRoot}\\EXPC.IPBanManager.exe", payload[0]);
        Assert.Contains("{#PortableRoot}\\LICENSES\\*", payload[1]);
        Assert.Contains("#define PortableRoot Root + \"\\artifacts\\portable\"", Source());
    }
    [Fact] public void AutomaticDesktopShortcutUsesStableCurrentUserNameAndEmbeddedIcon()
    {
        string source = Source();
        var icons = source.Split("[Icons]")[1].Split("[CustomMessages]")[0].Split('\n').Where(x => x.StartsWith("Name:")).ToArray();
        Assert.Equal(2, icons.Length);
        var desktop = Assert.Single(icons, x => x.Contains("{userdesktop}"));
        Assert.DoesNotContain("Tasks:", desktop); Assert.Contains("IconFilename: \"{app}\\EXPC.IPBanManager.exe\"", desktop);
        Assert.Contains("Name: \"{userdesktop}\\EXPC IPBan Manager\"", desktop);
        Assert.DoesNotContain("{#ProductVersion}", desktop); // Upgrades reuse the same shortcut instead of versioned duplicates.
    }
    [Fact] public void DirectShortcutsAndAnyFirstNormalLaunchUseAdministratorManifestWithoutLaunchHacks()
    {
        var root = new DirectoryInfo(AppContext.BaseDirectory);
        while (root != null && !File.Exists(Path.Combine(root.FullName, "EXPC-IPBan.sln"))) root = root.Parent;
        string manifest = File.ReadAllText(Path.Combine(root!.FullName, "src", "EXPC.IPBanManager.App", "app.manifest"));
        Assert.Contains("requestedExecutionLevel level=\"requireAdministrator\" uiAccess=\"false\"", manifest);
        Assert.DoesNotContain("[Run]", Source()); // Setup currently offers no first-launch action; no unelevated variant is introduced.
        Assert.DoesNotContain("cmd.exe", Source()); Assert.DoesNotContain("powershell.exe", Source());
    }
}
