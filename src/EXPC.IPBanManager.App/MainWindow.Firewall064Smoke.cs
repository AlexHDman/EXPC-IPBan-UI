using EXPC.IPBanManager.Core;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;

namespace EXPC.IPBanManager.App;

public partial class MainWindow
{
    private async Task<object[]> VerifyFirewall064Async(Action<string, FrameworkElement, double> capture)
    {
        if (!smoke || !renderingFixtures) throw new InvalidOperationException("Synthetic Firewall presentation only.");
        var checks = new List<object>();
        var original = VisualTreeHelper.GetDpi(this);
        try
        {
            foreach (var language in new[] { "ru", "en" })
            foreach (var scale in new[] { 1.0, 1.25, 1.5, 2.0 })
            foreach (var width in new[] { 960, 1440 })
            foreach (var missing in new[] { false, true })
            {
                preferences = new(language, true); ApplyPreferences();
                WindowState = WindowState.Normal; Width = width; Height = width == 960 ? 540 : 940;
                VisualTreeHelper.SetRootDpi(this, new DpiScale(scale, scale));
                string[] white = Enumerable.Range(1, 11).Select(i => "192.0.2." + i).ToArray();
                string[] black = Enumerable.Range(1, 23).Select(i => "203.0.113." + i).ToArray();
                string[] dynamic = Enumerable.Range(1, 4).Select(i => "198.51.100." + i).ToArray();
                var now = DateTimeOffset.UtcNow;
                snapshot = HealthyFixture() with { Whitelist = white, Blacklist = black,
                    CurrentBans = new() { ObservedAt = now, Available = true, Decisions = dynamic.Select(ip => new TemporaryBan(ip, now.AddMinutes(-1), now.AddHours(1))).ToArray() },
                    Firewall = new(true, true, true, white, missing ? dynamic.Take(3).ToArray() : dynamic, true) {
                        PermanentBlacklistRule = true, PermanentBlocked = missing ? black.Take(21).ToArray() : black } };
                Navigate("protection"); UpdateHeader(); RenderPage(); UpdateLayout();
                foreach (var expander in Descendants<Expander>(PageHost).Where(x => x.Header as string == L.Get("FirewallCoverageDetails"))) expander.IsExpanded = true;
                UpdateLayout();
                foreach (var category in Enum.GetValues<FirewallCategory>())
                {
                    var delta = BlockCoverage.Compare(snapshot, category);
                    var button = Descendants<Button>(PageHost).Single(x => x.Tag as string == "show-block-differences" && Equals(x.CommandParameter, category));
                    button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); UpdateLayout();
                    await Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
                    var grid = Descendants<DataGrid>(PageHost).Single(x => x.Name == "BlockDifferenceTable" && Equals(x.Tag, category));
                    var rows = grid.Items.Cast<BlockDifferenceRow>().ToArray();
                    if (!grid.IsVisible || grid.Columns.Count != 4 || rows.Any(r => r.Family != delta.RuleFamily) ||
                        rows.Count(r => r.Expected == "✓" && r.Effective == "—") != delta.MissingCount ||
                        rows.Count(r => r.Expected == "✓") != delta.ExpectedCount || rows.Count(r => r.Effective == "✓") != delta.EffectiveCount)
                        throw new InvalidOperationException("Firewall category/delta/details mismatch: " + category);
                    if (grid.ActualWidth > ((FrameworkElement)grid.Parent).ActualWidth + 1)
                        throw new InvalidOperationException("Firewall details overflow their layout container.");
                    button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                }
                if (snapshot.Overall != (missing ? "ATTENTION" : "PROTECTED")) throw new InvalidOperationException("Wrong contextual Firewall health.");
                if (width == 1440 && scale == 1) capture("firewall064-" + language + "-" + (missing ? "missing" : "complete"), this, scale);
                checks.Add(new { Check = "Three isolated Firewall families and inline expected/effective rows", language, scale, width, missing });
            }
        }
        finally { VisualTreeHelper.SetRootDpi(this, original); snapshot = HealthyFixture(); preferences = new("ru", true); ApplyPreferences(); }
        return checks.ToArray();
    }
}
