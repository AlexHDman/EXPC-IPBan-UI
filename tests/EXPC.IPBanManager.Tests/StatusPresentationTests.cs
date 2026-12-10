using EXPC.IPBanManager.App;
using EXPC.IPBanManager.Core;
using System.Text.Json;
using Xunit;

namespace EXPC.IPBanManager.Tests;

public class StatusPresentationTests
{
    private static Snapshot Healthy => ContractTests.Healthy with { Firewall = new(true, true, false, [], [], true) };

    [Theory]
    [InlineData("Running", true, "● RUNNING", StatusTone.Active)]
    [InlineData("Stopped", true, "○ STOPPED", StatusTone.Neutral)]
    [InlineData("Absent", false, "— ABSENT", StatusTone.Neutral)]
    [InlineData("StartPending", true, "⚠ STARTING", StatusTone.Warning)]
    [InlineData("StopPending", true, "⚠ STOPPING", StatusTone.Warning)]
    public void ServiceUsesStateMeaning(string state, bool exists, string text, StatusTone tone)
    {
        var result = StatusPresentation.Service(new Snapshot { Service = new(exists, state) });
        Assert.Equal(text, result.Text); Assert.Equal(tone, result.Tone);
    }

    [Fact]
    public void AbsentInstallationDoesNotReportMissingRequiredFiles()
    {
        var s = new Snapshot();
        foreach (var value in new[] { StatusPresentation.Folder(s), StatusPresentation.Executable(s), StatusPresentation.Config(s), StatusPresentation.Sqlite(s) })
        { Assert.Equal(StatusTone.Neutral, value.Tone); Assert.Equal("—", value.Text); }
    }

    [Fact]
    public void InstalledServiceRequiresFolderExeAndConfig()
    {
        var s = new Snapshot { Service = new(true, "Stopped") };
        foreach (var value in new[] { StatusPresentation.Folder(s), StatusPresentation.Executable(s), StatusPresentation.Config(s) })
        { Assert.Equal(StatusTone.Error, value.Tone); Assert.Equal("✕ MISSING", value.Text); }
    }

    [Fact]
    public void PresentAndValidFilesPass()
    {
        foreach (var value in new[] { StatusPresentation.Folder(Healthy), StatusPresentation.Executable(Healthy), StatusPresentation.Config(Healthy), StatusPresentation.Sqlite(Healthy with { Sqlite = true }) })
            Assert.Equal(StatusTone.Pass, value.Tone);
    }

    [Fact]
    public void InvalidXmlAndExeAreErrors()
    {
        Assert.Equal(new StatusText("✕ INVALID XML", StatusTone.Error), StatusPresentation.Config(Healthy with { ConfigValid = false }));
        Assert.Equal(new StatusText("✕ INVALID", StatusTone.Error), StatusPresentation.Executable(Healthy with { ExecutableValid = false }));
    }

    [Fact]
    public void MissingSqliteIsNotAnErrorEvenWhenInstalled() => Assert.Equal(StatusTone.Neutral, StatusPresentation.Sqlite(Healthy).Tone);

    [Fact]
    public void PolicyDistinguishesConfiguredUnconfiguredAndUnreadable()
    {
        Assert.Equal(new StatusText("✓ ACTIVE", StatusTone.Pass), StatusPresentation.Policy(Healthy));
        Assert.Equal(new StatusText("— NOT CONFIGURED", StatusTone.Neutral), StatusPresentation.Policy(Healthy with { PolicyValid = false }));
        Assert.Equal(new StatusText("⚠ ATTENTION", StatusTone.Warning), StatusPresentation.Policy(Healthy with { ConfigValid = false, PolicyValid = false }));
        Assert.Equal(StatusTone.Warning, StatusPresentation.Policy(Healthy with { Error = "IOException" }).Tone);
    }

    [Theory]
    [InlineData(true, true, "✓ ENABLED", StatusTone.Pass)]
    [InlineData(true, false, "⚠ DISABLED", StatusTone.Warning)]
    [InlineData(false, false, "✕ UNREADABLE", StatusTone.Error)]
    [InlineData(false, true, "✕ UNREADABLE", StatusTone.Error)]
    public void FirewallUsesReadabilityAndEnabledState(bool readable, bool enabled, string text, StatusTone tone)
    {
        var s = new Snapshot { Firewall = new(readable, false, false, [], [], enabled) };
        Assert.Equal(new StatusText(text, tone), StatusPresentation.Firewall(s));
    }

    [Fact]
    public void FirewallErrorCannotShowGreen()
    {
        var s = Healthy with { Firewall = Healthy.Firewall with { Error = "IOException" } };
        Assert.Equal(StatusTone.Error, StatusPresentation.Firewall(s).Tone);
        Assert.Equal(StatusTone.Neutral, StatusPresentation.WhitelistRule(s).Tone);
        Assert.Equal(StatusTone.Neutral, StatusPresentation.BlockRule(s).Tone);
    }

    [Fact]
    public void MissingWhitelistRuleOnlyWarnsWhenRequired()
    {
        var s = Healthy with { Whitelist = ["192.0.2.10"], Firewall = Healthy.Firewall with { WhitelistRule = false } };
        Assert.Equal(StatusTone.Warning, StatusPresentation.WhitelistRule(s).Tone);
        Assert.Equal(StatusTone.Neutral, StatusPresentation.WhitelistRule(s with { Whitelist = [] }).Tone);
        Assert.Equal(StatusTone.Neutral, StatusPresentation.WhitelistRule(s with { Service = new(true, "Stopped") }).Tone);
        Assert.Equal(StatusTone.Pass, StatusPresentation.WhitelistRule(Healthy).Tone);
    }

    [Fact]
    public void NoActiveBansMeansMissingBlockRuleIsNormal()
    {
        var s = Healthy with { Recent = [new("fixture", "192.0.2.10", "6", "1 day", "BANNED")] };
        Assert.Equal(new StatusText("—", StatusTone.Neutral), StatusPresentation.BlockRule(s));
        Assert.Equal(StatusTone.Warning, StatusPresentation.BlockRule(s with { Firewall = s.Firewall with { Blocked = ["192.0.2.10"] } }).Tone);
        Assert.Equal(StatusTone.Pass, StatusPresentation.BlockRule(s with { Firewall = s.Firewall with { BlockRule = true } }).Tone);
    }

    [Fact]
    public void UnreadableRulesAreUnknownNotAssumedAbsent()
    {
        Assert.Equal("— UNKNOWN", StatusPresentation.WhitelistRule(new Snapshot()).Text);
        Assert.Equal("— UNKNOWN", StatusPresentation.BlockRule(new Snapshot()).Text);
    }

    [Theory]
    [InlineData(false, "—", "—", StatusTone.Neutral)]
    [InlineData(true, "⚠ REQUIRED", "⚠ ACTIVE", StatusTone.Warning)]
    public void PendingFlagsAreNeutralOrWarning(bool pending, string reboot, string installer, StatusTone tone)
    {
        var s = Healthy with { PendingReboot = pending, InstallerActive = pending };
        Assert.Equal(new StatusText(reboot, tone), StatusPresentation.Reboot(s));
        Assert.Equal(new StatusText(installer, tone), StatusPresentation.Installer(s));
    }

    [Fact]
    public void ProbeFailureDoesNotPretendDefaultFalseMeansMissing()
    {
        var s = new Snapshot { Error = "UnauthorizedAccessException" };
        Assert.Equal(StatusTone.Error, StatusPresentation.ProbeError(s).Tone);
        Assert.Equal(StatusTone.Error, StatusPresentation.Service(s).Tone);
        Assert.Equal("— UNKNOWN", StatusPresentation.Folder(s).Text);
        Assert.Equal("— UNKNOWN", StatusPresentation.Config(s).Text);
        Assert.Equal("—", StatusPresentation.ProbeError(Healthy).Text);
    }

    [Fact]
    public void DiagnosticsPreserveActualValuesButNeverPrintBooleans()
    {
        var s = Healthy with { PendingReboot = true, Version = "4.1.0+0123456789abcdef" };
        var before = JsonSerializer.Serialize(s);
        var rows = StatusPresentation.Diagnostics(s);
        Assert.All(rows, row => Assert.DoesNotMatch(@"\b(?:True|False)\b", row.Value.Text));
        Assert.DoesNotContain(rows, row => row.Key.Contains("identity") || row.Key.Contains("process"));
        Assert.Contains(rows, row => row.Key == "Version" && row.Value.Text == s.Version);
        var raw = StatusPresentation.RawDiagnostics(s);
        Assert.Contains("PendingReboot=True", raw); Assert.Contains("BlockRule=False", raw);
        Assert.Equal(before, JsonSerializer.Serialize(s));
    }

    [Fact]
    public void ToneColorsMatchSemanticLanguage()
    {
        Assert.Equal("#39E78C", new StatusText("", StatusTone.Pass).Color);
        Assert.Equal("#39E78C", new StatusText("", StatusTone.Active).Color);
        Assert.Equal("#92ADB7", new StatusText("", StatusTone.Neutral).Color);
        Assert.Equal("#EABA60", new StatusText("", StatusTone.Warning).Color);
        Assert.Equal("#D77780", new StatusText("", StatusTone.Error).Color);
    }

    [Theory]
    [InlineData("ATTENTION: Service=Stopped; Profile=False; FirewallReadable=True")]
    [InlineData("ERROR: Service=Stopped; ProcessExists=False; IdentityValid=True")]
    [InlineData("diagnostic: UnknownFlag=True")]
    public void OperationPayloadsDoNotExposeRawBooleanDump(string raw)
    {
        var result = StatusPresentation.UserMessage(raw);
        Assert.DoesNotMatch(@"\b(?:True|False)\b", result);
        if (raw.StartsWith("ERROR")) Assert.StartsWith("ERROR", result);
        if (raw.StartsWith("ATTENTION")) Assert.StartsWith("ATTENTION", result);
    }

    [Fact]
    public void NormalOperationMessagesRemainUnchanged() => Assert.Equal("Служба остановлена.", StatusPresentation.UserMessage("Служба остановлена."));
}
