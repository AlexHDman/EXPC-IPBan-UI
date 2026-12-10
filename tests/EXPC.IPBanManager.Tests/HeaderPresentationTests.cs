using EXPC.IPBanManager.App;
using EXPC.IPBanManager.Core;
using Xunit;

namespace EXPC.IPBanManager.Tests;

[Collection("Language")]
public sealed class HeaderPresentationTests
{
    [Theory]
    [InlineData("ru", "✓ РАБОТАЕТ", "6-24-30 АКТИВНО")]
    [InlineData("en", "✓ RUNNING", "6-24-30 ACTIVE")]
    public void HealthyHeaderUsesCompactLocalizedSummary(string language, string service, string policy)
    {
        try
        {
            L.SetLanguage(language);
            var s = new Snapshot { Service = new(Exists: true, State: "Running"), PolicyValid = true };
            Assert.Equal(service, HeaderPresentation.Service(s).Text);
            Assert.Equal(policy, HeaderPresentation.Policy(s).Text);
        }
        finally { L.SetLanguage("ru"); }
    }

    [Theory]
    [InlineData("Stopped", true, "", StatusTone.Neutral)]
    [InlineData("Running", false, "", StatusTone.Error)]
    [InlineData("Running", true, "probe failed", StatusTone.Error)]
    public void HeaderDoesNotInventHealthyState(string state, bool identity, string error, StatusTone tone)
    {
        var s = new Snapshot { Service = new(Exists: true, State: state, IdentityValid: identity), Error = error };
        Assert.Equal(tone, HeaderPresentation.Service(s).Tone);
        Assert.DoesNotContain("✓", HeaderPresentation.Service(s).Text);
    }

    [Fact]
    public void AbsentAndInvalidPolicyRemainSemantic()
    {
        Assert.Equal(StatusTone.Neutral, HeaderPresentation.Service(new()).Tone);
        Assert.Equal(StatusTone.Neutral, HeaderPresentation.Policy(new()).Tone);
        Assert.Equal(StatusTone.Warning, HeaderPresentation.Policy(new() { Config = true, ConfigValid = false, PolicyValid = true }).Tone);
    }

    [Theory]
    [InlineData("4.1.0+0123456789abcdef", "v4.1.0")]
    [InlineData("—", "—")]
    [InlineData("Unknown", "—")]
    public void IpbanVersionIsSemanticOrUnavailable(string version, string expected) =>
        Assert.Equal(expected, HeaderPresentation.Version(new() { Version = version }));
}
