using EXPC.IPBanManager.App;
using Xunit;

namespace EXPC.IPBanManager.Tests;

public sealed class WindowPlacementTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void RuntimePlacementRoundTripsWithoutChangingPreferences(bool maximized)
    {
        string root = Path.Combine(Path.GetTempPath(), "EXPC-WindowPlacement-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            string path = Path.Combine(root, "window.local.json"), preferences = Path.Combine(root, "settings.local.json");
            new UserPreferences("en", true).Save(preferences);
            byte[] before = File.ReadAllBytes(preferences);
            Assert.Null(WindowPlacementStore.Load(path));
            var expected = new SavedWindowPlacement(-1920, 0, -720, 800, maximized);
            WindowPlacementStore.Save(path, expected);
            Assert.Equal(expected, WindowPlacementStore.Load(path));
            Assert.Equal(before, File.ReadAllBytes(preferences));
            Assert.Empty(Directory.GetFiles(root, "*.tmp"));
        }
        finally { Directory.Delete(root, true); }
    }

    [Theory]
    [InlineData(0, 0, 0, 0)]
    [InlineData(100, 100, 99, 99)]
    [InlineData(int.MinValue, 0, int.MaxValue, 800)]
    [InlineData(0, 0, 40000, 40000)]
    public void InvalidGeometryIsRejected(int left, int top, int right, int bottom) =>
        Assert.False(new SavedWindowPlacement(left, top, right, bottom, false).IsValid);

    [Fact]
    public void CompatibleLegacyUiSettingsAreCopiedOnceWithoutModifyingSharedData()
    {
        string root = Path.Combine(Path.GetTempPath(), "EXPC-UiMigration-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            string legacyPreferences = Path.Combine(root, "shared-settings.json"), personalPreferences = Path.Combine(root, "user-settings.json");
            string legacyPlacement = Path.Combine(root, "shared-window.json"), personalPlacement = Path.Combine(root, "user-window.json");
            new UserPreferences("en", true).Save(legacyPreferences);
            var window = new SavedWindowPlacement(100, 100, 1540, 1040, false);
            WindowPlacementStore.Save(legacyPlacement, window);
            byte[] settingsBefore = File.ReadAllBytes(legacyPreferences), windowBefore = File.ReadAllBytes(legacyPlacement);
            Assert.Equal(new UserPreferences("en", true), UserPreferences.LoadMigrating(personalPreferences, legacyPreferences));
            Assert.Equal(window, WindowPlacementStore.LoadMigrating(personalPlacement, legacyPlacement));
            new UserPreferences("ru").Save(personalPreferences);
            var personal = window with { Maximized = true };
            WindowPlacementStore.Save(personalPlacement, personal);
            Assert.Equal(new UserPreferences("ru"), UserPreferences.LoadMigrating(personalPreferences, legacyPreferences));
            Assert.Equal(personal, WindowPlacementStore.LoadMigrating(personalPlacement, legacyPlacement));
            Assert.Equal(settingsBefore, File.ReadAllBytes(legacyPreferences));
            Assert.Equal(windowBefore, File.ReadAllBytes(legacyPlacement));
        }
        finally { Directory.Delete(root, true); }
    }
}
