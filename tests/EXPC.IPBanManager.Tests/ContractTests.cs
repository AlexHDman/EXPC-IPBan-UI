using EXPC.IPBanManager.Core;
using EXPC.IPBanManager.Infrastructure.Windows;
using System.Text.Json;
using Xunit;

namespace EXPC.IPBanManager.Tests;

public class ContractTests
{
    private const string Xml = "<configuration><!--preserve--><appSettings><add key='Whitelist' value='192.0.2.10,198.51.100.20'/><add key='Blacklist' value='203.0.113.0/24'/><add key='Custom' value='keep'/></appSettings><extra value='keep'/></configuration>";
    [Fact] public void ConfigRead() => Assert.Equal("keep", ConfigDocument.Parse(Xml).Get("Custom"));
    [Fact]
    public void ConfigSetPreservesUnknownAndBlacklist()
    {
        var config = ConfigDocument.Parse(Xml); config.ApplyPolicy(); var roundtrip = ConfigDocument.Parse(config.Serialize());
        Assert.True(roundtrip.HasPolicy); Assert.Equal("keep", roundtrip.Get("Custom")); Assert.Equal("203.0.113.0/24", roundtrip.Get("Blacklist")); Assert.Contains("<!--preserve-->", config.Serialize()); Assert.Contains("extra", config.Serialize()); Assert.Equal(2, roundtrip.Entries("Whitelist").Length);
    }
    [Fact] public void MissingKeyCreatedOnce() { var config = ConfigDocument.Parse(Xml); config.Set("New", "first"); config.Set("New", "second"); Assert.Equal("second", ConfigDocument.Parse(config.Serialize()).Get("New")); }
    [Theory]
    [InlineData("<configuration>")]
    [InlineData("<wrong/>")]
    [InlineData("<configuration/>")]
    [InlineData("<!DOCTYPE x [<!ENTITY y SYSTEM 'file:///nonexistent'>]><configuration><appSettings/></configuration>")]
    [InlineData("<configuration><appSettings><add key='A'/><add key='A'/></appSettings></configuration>")]
    public void MalformedXmlFails(string xml) => Assert.ThrowsAny<Exception>(() => ConfigDocument.Parse(xml));
    [Theory]
    [InlineData("192.0.2.10", true)]
    [InlineData("198.51.100.20", true)]
    [InlineData("203.0.113.30", true)]
    [InlineData("127.0.0.1", true)]
    [InlineData("127.1", false)]
    [InlineData("0192.0.2.10", false)]
    [InlineData("192.0.2.256", false)]
    [InlineData("::1", false)]
    [InlineData("192.0.2.10 ", false)]
    [InlineData("0x7f000001", false)]
    [InlineData("", false)]
    public void StrictIPv4(string value, bool expected) => Assert.Equal(expected, ConfigDocument.IsIPv4(value));
    [Fact] public void WhitelistMergeAndDuplicate() { var c = ConfigDocument.Parse(Xml); Assert.True(c.AddWhitelist("203.0.113.30")); Assert.False(c.AddWhitelist("192.0.2.10")); Assert.Equal(3, c.Entries("Whitelist").Length); }
    [Fact] public void WhitelistRemoveOnlySelected() { var c = ConfigDocument.Parse(Xml); Assert.True(c.RemoveWhitelist("192.0.2.10")); Assert.False(c.RemoveWhitelist("192.0.2.10")); Assert.Equal(["198.51.100.20"], c.Entries("Whitelist")); }
    [Fact] public void PolicyChecksAllFiveKeys() { var c = ConfigDocument.Parse(Xml); c.ApplyPolicy(); Assert.True(c.HasPolicy); c.Set("MinimumTimeBetweenFailedLoginAttempts", "00:00:00:02"); Assert.False(c.HasPolicy); }
    [Fact] public void BlacklistCidrAndRanges() { var c = ConfigDocument.Parse(Xml); Assert.True(c.Blacklisted("203.0.113.30")); Assert.False(c.Blacklisted("192.0.2.10")); c.Set("Blacklist", "192.0.2.10-192.0.2.20"); Assert.True(c.Blacklisted("192.0.2.15")); }
    [Fact] public void UnsupportedBlacklistFailsClosed() { var c = ConfigDocument.Parse(Xml); c.Set("Blacklist", "unknown-host"); Assert.Throws<InvalidDataException>(() => c.Blacklisted("192.0.2.10")); }
    [Theory][InlineData("v4.1.0", "4.1.0.0")][InlineData("4_1_0", "4.1.0.0")][InlineData("4.1.0+build", "4.1.0.0")][InlineData("UNKNOWN", null)] public void VersionParsing(string input, string? expected) => Assert.Equal(expected, Versions.Parse(input)?.ToString());
    [Theory]
    [InlineData("4.1.0", "4.1.0.0", "UP TO DATE")]
    [InlineData("4.2.0", "4.1.0", "NO DOWNGRADE")]
    [InlineData("4.1.0", "4.2.0", "UPDATE AVAILABLE")]
    [InlineData("unknown", "4.2.0", "UNKNOWN")]
    public void UpdateDecision(string a, string b, string expected) => Assert.Equal(expected, Versions.Decision(a, b));
    [Fact]
    public void LogParserDefensive()
    {
        Assert.Null(BanParser.Parse("unrelated line")); var r = BanParser.Parse("2026-10-03 10:20:30 Banning ip address 192.0.2.10 count 6 duration 01:00:00:00"); Assert.NotNull(r); Assert.Equal("6", r.Count); Assert.Equal("192.0.2.10", r.Address); Assert.Equal("01:00:00:00", r.Duration); Assert.NotNull(BanParser.Parse("Firewall entries updated"));
    }
    [Fact] public void LogsRedactAddresses() => Assert.DoesNotContain("192.0.2.10", BanParser.Redact("IP 192.0.2.10"));
    [Fact] public async Task UnbanTimeoutDoesNotReportSuccess() => Assert.False(await UnbanWait.UntilAsync(() => Task.FromResult((true, false)), TimeSpan.Zero, TimeSpan.Zero));
    [Fact] public async Task UnbanRequiresBothPostconditions() { Assert.False(await UnbanWait.UntilAsync(() => Task.FromResult((false, true)), TimeSpan.Zero, TimeSpan.Zero)); Assert.True(await UnbanWait.UntilAsync(() => Task.FromResult((false, false)), TimeSpan.Zero, TimeSpan.Zero)); }
    internal static Snapshot Healthy => new() { Service = new(true, "Running", 42, "Delayed Automatic"), Folder = true, Executable = true, ExecutableValid = true, Config = true, ConfigValid = true, PolicyValid = true };
    [Fact]
    public void RecoveryClassification()
    {
        Assert.Equal(InstallationState.NOT_INSTALLED, new Snapshot().Classification);
        Assert.Equal(InstallationState.HEALTHY, Healthy.Classification);
        Assert.Equal(InstallationState.HEALTHY, (Healthy with { Service = new(true, "Stopped") }).Classification);
        Assert.Equal(InstallationState.ORPHAN_SERVICE, (Healthy with { Executable = false }).Classification);
        Assert.Equal(InstallationState.ORPHAN_FILES, (Healthy with { Service = new() }).Classification);
        Assert.Equal(InstallationState.BROKEN_CONFIG, (Healthy with { ConfigValid = false }).Classification);
        Assert.Equal(InstallationState.BROKEN_EXECUTABLE, (Healthy with { ExecutableValid = false }).Classification);
        Assert.Equal(InstallationState.HUNG_SERVICE, (Healthy with { Hung = true }).Classification);
        Assert.Equal(InstallationState.PARTIAL_INSTALL, (Healthy with { Config = false, ConfigValid = false }).Classification);
        Assert.Equal(InstallationState.UNKNOWN, (Healthy with { Error = "Access denied" }).Classification);
    }
    [Fact] public void ProtectedRequiresFirewallEvidence()
    {
        var running = Healthy with { ProcessExists = true, ProcessIdentityValid = true };
        Assert.False(running.Protected);
        Assert.False((running with { Firewall = new(true, false, false, [], [], true) }).Protected);
        Assert.Equal("READY", (running with { Firewall = new(true, false, true, [], [], true) }).Overall);
        Assert.True((running with { Firewall = new(true, false, true, [], ["203.0.113.40"], true) }).Protected);
        Assert.False((running with { Whitelist = ["192.0.2.10"], Firewall = new(true, true, true, [], [], true) }).Protected);
    }
    [Fact]
    public void BackupManifestAndIntegrity()
    {
        var root = new DirectoryInfo(AppContext.BaseDirectory); while (root != null && !File.Exists(Path.Combine(root.FullName, "EXPC-IPBan.sln"))) root = root.Parent;
        Assert.NotNull(root); string fixture = Path.Combine(root.FullName, "artifacts", "test-fixtures", Guid.NewGuid().ToString("N")); string install = Path.Combine(fixture, "install"); Directory.CreateDirectory(install); File.WriteAllText(Path.Combine(install, "ipban.config"), Xml);
        var service = new BackupService(install, Path.Combine(fixture, "data")); var backup = service.Create("Config", "Test", Healthy with { Service = new(true, "Stopped") }); BackupService.Verify(backup);
        var manifest = JsonSerializer.Deserialize<BackupManifest>(File.ReadAllText(Path.Combine(backup.Directory, "manifest.json"))); Assert.NotNull(manifest); Assert.Single(manifest.Files); Assert.Equal(64, manifest.Files[0].SHA256.Length); Assert.True(manifest.Quiescent);
        File.AppendAllText(Path.Combine(backup.Directory, "ipban.config"), "modified"); Assert.Throws<IOException>(() => BackupService.Verify(backup));
    }
}
