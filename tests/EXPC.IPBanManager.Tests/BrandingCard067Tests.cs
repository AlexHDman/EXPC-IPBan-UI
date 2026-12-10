using EXPC.IPBanManager.App;
using EXPC.IPBanManager.Core;
using System.Resources;
using System.Text.RegularExpressions;
using Xunit;

namespace EXPC.IPBanManager.Tests;

[Collection("Language")]
public class BrandingCard067Tests
{
    private static readonly ProtectionCardData Sample = new("SYNTHETIC-SERVER", "PROTECTED", "4.1.0", true,
        "ENFORCEMENT_CONFIRMED", 123, 7, 4, 2, new DateTimeOffset(2026, 10, 6, 12, 0, 0, TimeSpan.Zero));

    [Theory][InlineData("ru", "Карточка")][InlineData("en", "Card")]
    public void GlobalCardAndPresentationHaveOneCoherentLanguage(string language, string label)
    {
        try
        {
            L.SetLanguage(language); Assert.Equal(label, L.Get("ExportProtectionCard"));
            var p = ProtectionCardRenderer.Describe(Sample);
            Assert.Equal("EXPC IPBan Manager", p.Title);
            var text = string.Join("\n", new[] { p.Subtitle, p.Status, p.Enforcement, p.Policy, p.Service, p.PolicyStatus, p.FirewallStatus, p.Privacy, p.Slogan }.Concat(p.MetricLabels));
            Assert.DoesNotContain("RDP SECURITY SOLUTION", text); Assert.DoesNotContain("EXPC SOFTWARE EXPERIENCE", text);
            if (language == "en") Assert.DoesNotMatch("[А-Яа-яЁё]", text);
            else Assert.DoesNotMatch("[A-Za-z]", text.Replace("RDP", "").Replace("Windows Firewall", "").Replace("IP", ""));
            Assert.Equal(new[] { "123", "7", "4", "2" }, p.MetricValues);
        }
        finally { L.SetLanguage("ru"); }
    }

    [Theory][InlineData("ru")][InlineData("en")]
    public void CardUnavailableMetricsAndUnverifiedProtectionRemainHonest(string language)
    {
        try
        {
            L.SetLanguage(language);
            var p = ProtectionCardRenderer.Describe(Sample with { Status = "ATTENTION", EnforcementReason = "FIREWALL_UNREADABLE", PolicyActive = false,
                FailedLogins = null, UniqueSources = null, ActiveBlocks = null, NewBans = null });
            Assert.All(p.MetricValues, x => Assert.Equal("—", x));
            Assert.Equal(L.Display("ATTENTION"), p.Status); Assert.Equal(L.Get("CardUnverified"), p.FirewallStatus);
            Assert.Equal(L.Get("CardPolicyInactive"), p.Policy); Assert.DoesNotContain(L.Get("CardProtectedHero"), p.Status);
        }
        finally { L.SetLanguage("ru"); }
    }

    [Fact] public void ExportUsesApprovedTransparentFooterAndRejectedBrandingIsNotPackaged()
    {
        var assembly = typeof(ProtectionCardRenderer).Assembly;
        var resource = new ResourceManager(assembly.GetName().Name + ".g", assembly);
        using var image = resource.GetStream(ProtectionCardRenderer.LogoResource);
        Assert.NotNull(image); Assert.Null(resource.GetStream("brand/expc_logo.png"));
        var root = new DirectoryInfo(AppContext.BaseDirectory);
        while (root != null && !File.Exists(Path.Combine(root.FullName, "EXPC-IPBan.sln"))) root = root.Parent;
        string source = File.ReadAllText(Path.Combine(root!.FullName, "src", "EXPC.IPBanManager.App", "ProtectionCardRenderer.cs"));
        Assert.Single(Regex.Matches(source, @"dc\.DrawImage\(logo,"));
        Assert.DoesNotContain("RDP SECURITY SOLUTION", source); Assert.DoesNotContain("EXPC SOFTWARE EXPERIENCE", source);
        string dashboard = File.ReadAllText(Path.Combine(root.FullName, "src", "EXPC.IPBanManager.App", "MainWindow.Dashboard.cs"));
        Assert.DoesNotContain("export-protection-card", dashboard);
    }
}
