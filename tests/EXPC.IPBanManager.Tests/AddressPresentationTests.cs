using EXPC.IPBanManager.App;
using EXPC.IPBanManager.Core;
using System.Text.Json;
using Xunit;

namespace EXPC.IPBanManager.Tests;

public sealed class AddressPresentationTests
{
    [Fact]
    public void ConfirmedActiveAddressSymbolsAreEmerald()
    {
        Assert.Equal("#39E78C", new AddressRow("192.0.2.10", "★ ⚙ ✓", "").Color);
        Assert.Equal("#39E78C", new AddressRow("203.0.113.30", "●", "").Color);
    }

    [Fact]
    public void AddressWarningIsAmberAndTakesPriority()
    {
        Assert.Equal("#EABA60", new AddressRow("192.0.2.10", "⚙ ⚠", "").Color);
        Assert.Equal("#EABA60", new AddressRow("192.0.2.10", "● ⚠", "").Color);
    }

    [Fact]
    public void PresetOnlyAndAbsentAddressStatesAreMuted()
    {
        Assert.Equal("#92ADB7", new AddressRow("192.0.2.10", "★ —", "").Color);
        Assert.Equal("#92ADB7", new AddressRow("192.0.2.10", "—", "").Color);
    }

    private static Snapshot Healthy => ContractTests.Healthy with
    {
        Whitelist = ["192.0.2.10", "198.51.100.20"],
        Firewall = new(true, true, true, ["192.0.2.10", "198.51.100.20"], ["203.0.113.30"], true)
    };

    [Fact]
    public void WhitelistUnionShowsActualAddressesAndCompactOrigins()
    {
        var rows = AddressPresentation.Whitelist(Healthy, ["192.0.2.10", "203.0.113.30"]);
        Assert.Equal(["192.0.2.10", "198.51.100.20", "203.0.113.30"], rows.Select(x => x.Address));
        Assert.Equal(["★ ⚙ ✓", "⚙ ✓", "★ —"], rows.Select(x => x.State));
        Assert.All(rows, row => Assert.DoesNotContain("скрыт", row.Address));
        Assert.All(rows, row => Assert.DoesNotContain("Config / runtime", row.State));
    }

    [Fact]
    public void DuplicateEntriesDoNotMakeDuplicateRows()
    {
        var state = Healthy with { Whitelist = ["192.0.2.10", "192.0.2.10", " "] };
        var rows = AddressPresentation.Whitelist(state, ["192.0.2.10", "203.0.113.30", "203.0.113.30", ""]);
        Assert.Equal(2, rows.Length);
        Assert.Equal("★ ⚙ ✓", rows[0].State);
        Assert.Equal("★ —", rows[1].State);
    }

    [Fact]
    public void PresetOnlyDoesNotClaimActiveEvenWhenFirewallContainsAddress()
    {
        var rows = AddressPresentation.Whitelist(Healthy with { Whitelist = [] }, ["192.0.2.10"]);
        Assert.Equal("★ —", Assert.Single(rows).State);
    }

    [Fact]
    public void ConfigEntryWithoutActualFirewallEvidenceNeedsAttention()
    {
        var rows = AddressPresentation.Whitelist(Healthy with { Firewall = Healthy.Firewall with { Whitelist = ["192.0.2.10"] } }, []);
        Assert.Equal("⚙ ✓", rows[0].State);
        Assert.Equal("⚙ ⚠", rows[1].State);
    }

    [Fact]
    public void ActiveRequiresRunningServiceAndValidConfigAndReadableEnabledRule()
    {
        foreach (var state in new[]
        {
            Healthy with { Service = new(true, "Stopped") },
            Healthy with { Service = new() },
            Healthy with { Service = Healthy.Service with { IdentityValid = false } },
            Healthy with { ConfigValid = false },
            Healthy with { Error = "Fixture" },
            Healthy with { Firewall = Healthy.Firewall with { Readable = false } },
            Healthy with { Firewall = Healthy.Firewall with { Enabled = false } },
            Healthy with { Firewall = Healthy.Firewall with { WhitelistRule = false } },
            Healthy with { Firewall = Healthy.Firewall with { Error = "Fixture" } }
        })
        {
            var rows = AddressPresentation.Whitelist(state, []);
            Assert.All(rows, row => { Assert.Equal("⚙ ⚠", row.State); Assert.NotEmpty(row.Detail); });
        }
    }

    [Fact]
    public void DisplayDoesNotModifyOrPersistRuntimeInputs()
    {
        var state = Healthy;
        string[] preset = ["203.0.113.30"];
        string before = JsonSerializer.Serialize(state);
        _ = AddressPresentation.Whitelist(state, preset);
        _ = AddressPresentation.Blocked(state);
        Assert.Equal(before, JsonSerializer.Serialize(state));
        Assert.Equal(["203.0.113.30"], preset);
    }

    [Fact]
    public void NoConfigAndNoPresetProducesNoPlaceholderRows() => Assert.Empty(AddressPresentation.Whitelist(new(), []));

    [Fact]
    public void BlockedShowsOnlyActualFirewallEntriesWithLatestKnownBanDuration()
    {
        var state = Healthy with
        {
            Recent =
            [
                new("fixture", "203.0.113.30", "6", "", "PREPARING"),
                new("fixture", "203.0.113.30", "6", "01:00:00:00", "BANNED"),
                new("fixture", "203.0.113.30", "6", "00:01:00:00", "BANNED"),
                new("fixture", "198.51.100.20", "6", "01:00:00:00", "BANNED")
            ]
        };
        var row = Assert.Single(AddressPresentation.Blocked(state));
        Assert.Equal("203.0.113.30", row.Address);
        Assert.Equal("●", row.State);
        Assert.Equal("01:00:00:00", row.Detail);
    }

    [Fact]
    public void MissingDurationIsNeutralNotGuessed() => Assert.Equal("—", Assert.Single(AddressPresentation.Blocked(Healthy)).Detail);

    [Fact]
    public void HistoricalBansAreNotPresentedAsCurrentlyBlocked()
    {
        var state = Healthy with { Firewall = Healthy.Firewall with { Blocked = [] }, Recent = [new("fixture", "203.0.113.30", "6", "01:00:00:00", "BANNED")] };
        Assert.Empty(AddressPresentation.Blocked(state));
    }

    [Fact]
    public void UnconfirmedBlockedEntriesAreNotGreenActive()
    {
        foreach (var firewall in new[]
        {
            Healthy.Firewall with { Readable = false }, Healthy.Firewall with { Enabled = false },
            Healthy.Firewall with { BlockRule = false }, Healthy.Firewall with { Error = "Fixture" }
        })
            Assert.Equal("⚠", Assert.Single(AddressPresentation.Blocked(Healthy with { Firewall = firewall })).State);
        Assert.Equal("⚠", Assert.Single(AddressPresentation.Blocked(Healthy with { Error = "Fixture probe failure" })).State);
    }
}
