using EXPC.IPBanManager.Core;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace EXPC.IPBanManager.App;

public partial class MainWindow
{
    private async Task<object[]> VerifyVisualRefactorAsync(Action<string, FrameworkElement, double> capture)
    {
        if (!smoke || !renderingFixtures) throw new InvalidOperationException("Synthetic visual verification only.");
        var checks = new List<object>();
        VisualTreeHelper.SetRootDpi(this, new DpiScale(1, 1)); Width = 1920; Height = 1080;
        foreach (string language in new[] { "ru", "en" })
        {
            preferences = new(language, true); ApplyPreferences(); snapshot = HealthyFixture();
            actions.Report(UiActionPhase.Idle, "", "", "home"); UpdateHeader();
            foreach (string action in new[] { "start", "stop", "restart", "repair", "reinstall", "do-profile", "apply-preset" })
            {
                snapshot = HealthyFixture() with { Service = HealthyFixture().Service with { State = "Stopped" } }; UpdateHeader();
                if (HeaderService.Text.Contains("✓")) throw new InvalidOperationException("Stopped service shown running.");
                snapshot = HealthyFixture(); UpdateHeader();
                if (HeaderService.Text != L.Get("HeaderRunning")) throw new InvalidOperationException("Header did not immediately consume refreshed service state.");
                checks.Add(new { Check = "Stopped to Running snapshot binding; not a live SCM operation", language, action });
            }
            foreach (string target in PageMap.Pages)
            {
                Navigate(target); RenderPage(); UpdateLayout(); await Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
                if (Navigation.Items.Count != 7) throw new InvalidOperationException("Sidebar not consolidated.");
                if (Math.Abs(HeaderSummary.ActualHeight - HeaderProtection.ActualHeight) > 1 || Math.Abs(HeaderSummary.ActualWidth - HeaderProtection.ActualWidth) > 1)
                    throw new InvalidOperationException("Header status geometry differs.");
                if (ProductTitle.Foreground is not LinearGradientBrush || ProductTitle.FontSize < 36) throw new InvalidOperationException("Native display title missing.");
                CheckBrandingIdentity();
                if (!Descendants<TextBlock>(FooterSurface).ToHashSet().SetEquals(new[] { Footer, FooterSlogan }))
                    throw new InvalidOperationException("Footer must contain only the dynamic status and brand slogan.");
                if (target is "protection" or "maintenance" or "system")
                {
                    var pair = Descendants<Grid>(PageHost).Single(x => x.Name == "PairedCards");
                    if (pair.ColumnDefinitions.Count == 2 && Math.Abs(((FrameworkElement)pair.Children[0]).ActualHeight - ((FrameworkElement)pair.Children[1]).ActualHeight) > 1)
                        throw new InvalidOperationException("Paired cards not balanced.");
                }
                if (target == "blocked")
                {
                    var tabs = Descendants<TabControl>(PageHost).Single(x => x.Name == "BlockSections"); tabs.SelectedIndex = 1; UpdateLayout();
                    if (!Descendants<DataGrid>(tabs).Any(x => x.Items.Count == snapshot.Recent.Length)) throw new InvalidOperationException("Recent history not reachable.");
                    tabs.SelectedIndex = 0; UpdateLayout();
                    await Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
                    if (!table!.IsVisible || table.ActualHeight < 100) throw new InvalidOperationException("Active blocks not restored after history tab.");
                }
                if (target == "install")
                {
                    foreach (var button in Descendants<Button>(PageHost).Where(x => (x.Tag as string)?.StartsWith("nav:", StringComparison.Ordinal) == true))
                    foreach (var label in Descendants<TextBlock>(button))
                    {
                        var natural = new TextBlock { Text = label.Text, FontSize = label.FontSize, FontFamily = label.FontFamily,
                            FontWeight = label.FontWeight, TextWrapping = label.TextWrapping };
                        natural.Measure(new Size(label.ActualWidth, double.PositiveInfinity));
                        var bounds = label.TransformToAncestor(button).TransformBounds(new Rect(label.RenderSize));
                        if (natural.DesiredSize.Height > label.ActualHeight + 1 || bounds.Bottom > button.ActualHeight + 1)
                            throw new InvalidOperationException("Installation step description clipped.");
                    }
                }
                capture("visual063-" + language + "-" + target, this, 1);
                checks.Add(new { Check = "Native header, assets, page geometry, consolidated navigation", language, target });
            }
            foreach (string target in new[] { "home", "protection", "maintenance" })
            {
                snapshot = HealthyFixture() with { Blacklist = ["203.0.113.40", "192.0.2.90"],
                    Firewall = HealthyFixture().Firewall with { PermanentBlacklistRule = true, PermanentBlocked = ["203.0.113.40"] } };
                Navigate(target); UpdateHeader(); RenderPage(); UpdateLayout();
                var button = Descendants<Button>(PageHost).Single(x => x.Tag as string == "show-block-differences" && x.CommandParameter is FirewallCategory.PermanentBlacklist);
                button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); UpdateLayout();
                await Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
                var differences = Descendants<DataGrid>(PageHost).Single(x => x.Name == "BlockDifferenceTable");
                if (differences.Items.Count != 2 || !differences.IsVisible || actions.Pending != null)
                    throw new InvalidOperationException("Actionable coverage differences did not open inline.");
                capture("visual063-differences-" + language + "-" + target, this, 1);
                checks.Add(new { Check = "Actual show-differences button expands inline data", language, target });
            }
            foreach (bool reduced in new[] { true, false })
            {
                preferences = new(language, reduced); ApplyPreferences(); snapshot = HealthyFixture(); Navigate("whitelist"); RenderPage(); UpdateLayout();
                var import = Descendants<Button>(PageHost).Single(x => x.Tag as string == "import-preset");
                bool expectedAnimation = !reduced && SystemParameters.ClientAreaAnimation;
                if (AccentMotion.GetIsEnabled(import) != expectedAnimation) throw new InvalidOperationException("Import ignored Reduced Motion/system animation.");
                var shimmer = (Border)import.Template.FindName("AccentShimmer", import);
                if (shimmer.HasAnimatedProperties != expectedAnimation) throw new InvalidOperationException("Import animation state is incorrect.");
                checks.Add(new { Check = "Reduced Motion/static edge or subtle import shimmer", language, reduced, expectedAnimation });
            }
        }
        snapshot = HealthyFixture(); preferences = new("ru", true); ApplyPreferences();
        return checks.ToArray();
    }
}
