using EXPC.IPBanManager.App;
using EXPC.IPBanManager.Core;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Xunit;

namespace EXPC.IPBanManager.Tests;

[Collection("Language")]
public class Visual063Tests
{
    [Theory]
    [InlineData("PrimaryEmeraldButton")][InlineData("SecondaryCyanButton")][InlineData("VioletButton")]
    [InlineData("GoldButton")][InlineData("MutedDangerButton")][InlineData("NeutralButton")]
    public void SemanticButtonsShareGeometryAndKeepIdentityWhenDisabled(string key) => ThemeRegressionTests.Sta(() =>
    {
        var resources = ThemeRegressionTests.Theme();
        var button = new Button { Content = "Synthetic action", Style = (Style)resources[key] };
        button.Resources.MergedDictionaries.Add(resources); button.ApplyTemplate();
        button.Measure(new Size(300, 60)); button.Arrange(new Rect(0, 0, 300, 60)); button.UpdateLayout();
        var frame = (Border)button.Template.FindName("Frame", button);
        Assert.Equal(16, button.FontSize); Assert.Equal(new CornerRadius(6), frame.CornerRadius);
        var edge = frame.BorderBrush; button.IsEnabled = false; button.UpdateLayout();
        Assert.Same(edge, frame.BorderBrush); Assert.Equal(.58, frame.Opacity);
        Assert.IsType<SolidColorBrush>(frame.Background);
    });

    [Theory][InlineData("ru", "Запуск...")][InlineData("en", "Starting...")]
    public void StartupAndServiceWordingIsLocalizedAndExplicit(string language, string start)
    {
        try
        {
            L.SetLanguage(language); Assert.Equal(start, L.Get("Starting")); Assert.Equal(start, L.Get("UI262"));
            foreach (string key in new[] { "UI109", "UI110", "state.restart", "state.Repair", "state.Reinstall over", "state.Force Reinstall" }) Assert.Contains("IPBan", L.Get(key));
            Assert.DoesNotContain("wizard", L.Get("UI146"), StringComparison.OrdinalIgnoreCase);
        }
        finally { L.SetLanguage("ru"); }
    }

    [Fact] public void ExtraEffectiveAddressesDoNotMakeValidSetCountsInconsistent()
    {
        var delta = new BlockCoverageDelta(["192.0.2.10", "192.0.2.20"], ["192.0.2.10", "203.0.113.30"], ["192.0.2.20"], true, "");
        Assert.True(BlockDifferencePresentation.IsConsistent(delta)); Assert.Equal(2, delta.ExpectedCount);
        Assert.Equal(2, delta.EffectiveCount); Assert.Equal(1, delta.MissingCount);
    }
    [Fact] public void InconsistentModelIsFlaggedNotCorrected()
    {
        var delta = new BlockCoverageDelta(["192.0.2.10"], [], [], true, "");
        Assert.False(BlockDifferencePresentation.IsConsistent(delta)); Assert.Empty(delta.Missing!);
        Assert.Equal(0, delta.MissingCount);
    }
    [Fact] public void DuplicateCountContradictionIsFlaggedWithoutDroppingOriginalValues()
    {
        var delta = new BlockCoverageDelta(["192.0.2.10", "192.0.2.10"], [], ["192.0.2.10"], true, "");
        Assert.False(BlockDifferencePresentation.IsConsistent(delta)); Assert.Equal(2, delta.ExpectedCount);
    }
    [Theory][InlineData(true)][InlineData(false)]
    public void DetailsButtonRequiresActualComparisonData(bool addresses)
    {
        var delta = new BlockCoverageDelta(addresses ? ["192.0.2.10"] : [], null, null, true, "FIREWALL_UNREADABLE");
        Assert.Equal(addresses, BlockDifferencePresentation.HasDetails(delta));
        Assert.True(BlockDifferencePresentation.IsConsistent(delta)); Assert.Null(delta.MissingCount);
    }
    [Fact] public void RecentNavigationHasNoSeparatePage()
    { Assert.Equal("blocked", PageMap.Canonical("recent")); Assert.DoesNotContain("recent", PageMap.Pages); Assert.Equal(7, PageMap.Pages.Length); }
}
