using EXPC.IPBanManager.Core;
using EXPC.IPBanManager.App;
using EXPC.IPBanManager.Infrastructure.Windows;
using System.Text.Json;
using System.Windows.Media.Imaging;
using Xunit;

namespace EXPC.IPBanManager.Tests;

[Collection("Language")]
public class Product060Tests
{
    private static Snapshot Healthy => ContractTests.Healthy with { ProcessExists = true, ProcessIdentityValid = true,
        Firewall = new(true, false, true, [], ["203.0.113.40"], true) };

    [Theory]
    [InlineData("profile", "protection")][InlineData("check", "protection")]
    [InlineData("update", "maintenance")][InlineData("recovery", "maintenance")]
    [InlineData("service", "system")][InlineData("settings", "system")]
    [InlineData("whitelist", "whitelist")][InlineData("blocked", "blocked")][InlineData("recent", "blocked")]
    public void OldNavigationMigratesWithoutChangingActionIdentity(string oldPage, string current)
    { Assert.Equal(current, PageMap.Canonical(oldPage)); Assert.Contains(current, PageMap.Pages); Assert.Equal(7, PageMap.Pages.Length); }

    [Theory]
    [InlineData("PROFILE_INACTIVE", "protection")][InlineData("SERVICE_STOPPED", "system")]
    [InlineData("DYNAMIC_RULE_DISABLED", "protection")][InlineData("FIREWALL_UNREADABLE", "protection")]
    [InlineData("CONFIG_INVALID", "protection")][InlineData("REBOOT_REQUIRED", "maintenance")]
    [InlineData("TRUSTED_LIST_MISMATCH", "protection")][InlineData("PROCESS_IDENTITY_INVALID", "protection")]
    [InlineData("RULE_SCOPE_UNVERIFIED", "protection")][InlineData("EVIDENCE_STALE", "protection")]
    public void AttentionAlwaysHasReasonAndDestinationAndClears(string code, string page)
    {
        var s = code switch
        {
            "PROFILE_INACTIVE" => Healthy with { PolicyValid = false },
            "SERVICE_STOPPED" => Healthy with { Service = Healthy.Service with { State = "Stopped" } },
            "DYNAMIC_RULE_DISABLED" => Healthy with { Firewall = Healthy.Firewall with { BlockRuleDisabled = true } },
            "FIREWALL_UNREADABLE" => Healthy with { Firewall = Healthy.Firewall with { Readable = false } },
            "CONFIG_INVALID" => Healthy with { ConfigValid = false },
            "REBOOT_REQUIRED" => Healthy with { PendingReboot = true },
            "TRUSTED_LIST_MISMATCH" => Healthy with { Whitelist = ["192.0.2.10"] },
            "PROCESS_IDENTITY_INVALID" => Healthy with { ProcessIdentityValid = false },
            "RULE_SCOPE_UNVERIFIED" => Healthy with { Firewall = Healthy.Firewall with { ScopeVerified = false } },
            _ => Healthy with { Firewall = Healthy.Firewall with { ObservedAt = DateTimeOffset.UtcNow.AddMinutes(-2) } }
        };
        Assert.False(s.Protected); Assert.Contains(new ProtectionIssue(code, page), ProtectionHealth.Issues(s));
        Assert.Empty(ProtectionHealth.Issues(Healthy)); Assert.True(Healthy.Protected);
        Assert.Contains("issue." + code, L.Keys);
    }

    [Fact] public void EmptyTrustedListAndNoBansAreReadyNotAnEnforcementClaim()
    {
        var s = Healthy with { Firewall = Healthy.Firewall with { Blocked = [] } };
        Assert.Equal("READY", s.Overall); Assert.Empty(ProtectionHealth.Issues(s));
        Assert.Empty(ProtectionVerification.Failures(s, true, []));
    }
    [Fact] public void KnownPermanentBlockCannotDisappearWithoutAttention()
    { var s = Healthy with { Blacklist = ["198.51.100.20"] }; Assert.False(s.Protected); Assert.Contains("BLACKLIST_FIREWALL", ProtectionVerification.Failures(s, true, [])); }
    [Fact] public void ActiveBlockMetricCountsUniqueAddressesNotRuleEntriesOrRanges()
    {
        Assert.Equal(1, ProtectionHealth.Enforcement(Healthy with { Firewall = Healthy.Firewall with { Blocked = ["203.0.113.40", "203.0.113.40"] } }).ActiveBlocks);
        Assert.Null(ProtectionHealth.Enforcement(Healthy with { Firewall = Healthy.Firewall with { Blocked = ["203.0.113.0/24"] } }).ActiveBlocks);
    }
    [Theory]
    [InlineData("Login failure count=3", ActivityStage.Detected, 3)]
    [InlineData("Login failure count=6", ActivityStage.Threshold, 6)]
    [InlineData("Banning ip address", ActivityStage.Ban, null)]
    [InlineData("Unbanning ip address", ActivityStage.Unblocked, null)]
    public void NativeActivityRequiresTimestampAndUnambiguousSource(string message, ActivityStage stage, int? count)
    {
        var result = ActivityParser.Parse("2026-10-04 12:30:00 | " + message + " 203.0.113.40");
        Assert.NotNull(result); Assert.Equal(stage, result.Stage); Assert.Equal(count, result.Count);
        Assert.Null(ActivityParser.Parse(message + " 203.0.113.40"));
        Assert.Null(ActivityParser.Parse("2026-10-04 12:30:00 | " + message + " 203.0.113.40 192.0.2.10"));
    }
    [Fact] public void GlobalFirewallLineNeverProvesPerAddressEnforcement() => Assert.Null(ActivityParser.Parse("2026-10-04 12:30:00 | Firewall entries updated 203.0.113.40"));
    [Fact] public void UniqueSourcesAreNormalizedNotEventCount()
    { Assert.Equal(2, ActivityParser.UniqueSources(["192.0.2.10", "::ffff:192.0.2.10", "203.0.113.40", "-", "127.0.0.1", "0.0.0.0", null])); }
    [Fact] public void PrivacyCardContainsOnlyAllowlistedAggregates()
    {
        var s = Healthy with { Whitelist = ["192.0.2.10"], Activity = new() { ObservedAt = DateTimeOffset.UtcNow,
            FailedLogins = 12, UniqueSources = 2, Events = [new(DateTimeOffset.Now, "198.51.100.20", ActivityStage.Attempt)] } };
        string serialized = JsonSerializer.Serialize(ProtectionCardData.From(s, "SYNTHETIC-SERVER", DateTimeOffset.Now));
        foreach (string forbidden in new[] { "192.0.2.10", "198.51.100.20", "203.0.113.40", "Whitelist", "Events", "Pid", "RawLog", "C:\\" })
            Assert.DoesNotContain(forbidden, serialized, StringComparison.Ordinal);
    }
    [Fact] public void UnavailableOrStaleMetricsDoNotFabricateZero()
    {
        var card = ProtectionCardData.From(Healthy, "SERVER", DateTimeOffset.Now); Assert.Null(card.FailedLogins); Assert.Null(card.NewBans);
        card = ProtectionCardData.From(Healthy with { Activity = new() { ObservedAt = DateTimeOffset.UtcNow.AddMinutes(-2), FailedLogins = 99 } }, "SERVER", DateTimeOffset.Now);
        Assert.Null(card.FailedLogins);
    }
    [Fact] public void CardStatusAndEnforcementUseTheSameEvidenceClock()
    {
        var observed = DateTimeOffset.UtcNow;
        var s = Healthy with { Firewall = Healthy.Firewall with { ObservedAt = observed } };
        var card = ProtectionCardData.From(s, "SYNTHETIC-SERVER", observed.AddMinutes(2));
        Assert.Equal("ATTENTION", card.Status); Assert.Equal("EVIDENCE_STALE", card.EnforcementReason);
        Assert.Null(card.ActiveBlocks);
    }
    [Theory][InlineData("ru")][InlineData("en")]
    public void CardExportsDeterministicPngWithoutRawData(string language)
    {
        Exception? failure = null;
        var thread = new Thread(() => {
            try {
                L.SetLanguage(language);
                var data = ProtectionCardData.From(Healthy, "SYNTHETIC-SERVER", new DateTimeOffset(2026,10,4,12,0,0,TimeSpan.Zero));
                var bytes = ProtectionCardRenderer.Png(data, language);
                for (int repeat = 0; repeat < 20; repeat++) {
                    var next=ProtectionCardRenderer.Png(data, language);
                    AssertSamePng(bytes, next);
                }
                using var stream = new MemoryStream(bytes); var image = BitmapDecoder.Create(stream, BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
                Assert.Equal(ProtectionCardRenderer.Width, image.Frames[0].PixelWidth); Assert.Equal(ProtectionCardRenderer.Height, image.Frames[0].PixelHeight);
            } catch (Exception ex) { failure = ex; } finally { L.SetLanguage("ru"); }
        }); thread.SetApartmentState(ApartmentState.STA); thread.Start(); thread.Join();
        if (failure != null) throw failure;
    }
    [Theory][InlineData("ru")][InlineData("en")]
    public void ExplicitCardLocaleIsolatedFromConcurrentGlobalLanguageChanges(string locale)
    {
        Exception? failure=null;
        var thread=new Thread(()=>{
            using var stop=new CancellationTokenSource();
            var changing=Task.Run(()=>{while(!stop.IsCancellationRequested){L.SetLanguage("en");L.SetLanguage("ru");}});
            try {
                var data=ProtectionCardData.From(Healthy,"SYNTHETIC-SERVER",new DateTimeOffset(2026,10,4,12,0,0,TimeSpan.Zero));
                var expected=ProtectionCardRenderer.Png(data,locale);
                for(int i=0;i<5;i++)AssertSamePng(expected, ProtectionCardRenderer.Png(data, locale));
            } catch(Exception ex){failure=ex;}
            finally{stop.Cancel();changing.GetAwaiter().GetResult();L.SetLanguage("ru");}
        });
        thread.SetApartmentState(ApartmentState.STA);thread.Start();thread.Join();if(failure!=null)throw failure;
    }

    private static void AssertSamePng(byte[] expected, byte[] actual)
    {
        if (!expected.AsSpan().SequenceEqual(actual))
        {
            static byte[] Pixels(byte[] png)
            {
                using var stream = new MemoryStream(png);
                var frame = BitmapDecoder.Create(stream, BitmapCreateOptions.None, BitmapCacheOption.OnLoad).Frames[0];
                var bitmap = new FormatConvertedBitmap(frame, System.Windows.Media.PixelFormats.Bgra32, null, 0);
                int stride = bitmap.PixelWidth * 4;
                var bytes = new byte[stride * bitmap.PixelHeight];
                bitmap.CopyPixels(bytes, stride, 0);
                return bytes;
            }

            var first = Pixels(expected);
            var second = Pixels(actual);
            var differingPixels = Enumerable.Range(0, first.Length / 4)
                .Where(i => !first.AsSpan(i * 4, 4).SequenceEqual(second.AsSpan(i * 4, 4)))
                .ToArray();
            string positions = string.Join(", ", differingPixels.Take(12)
                .Select(i => (i % ProtectionCardRenderer.Width, i / ProtectionCardRenderer.Width)));
            Assert.Fail($"PNG bytes differ. Decoded pixels changed: {differingPixels.Length}. First positions: {positions}");
        }
    }
}
