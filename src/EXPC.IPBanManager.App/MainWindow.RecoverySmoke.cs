using EXPC.IPBanManager.Core;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;

namespace EXPC.IPBanManager.App;

public partial class MainWindow
{
    private async Task<object[]> VerifyRecoveryResultPresentationAsync(Action<string, FrameworkElement, double> capture)
    {
        if (!smoke || !renderingFixtures) throw new InvalidOperationException("Synthetic recovery presentation only.");
        var checks = new List<object>();
        Width = 1440; Height = 940;
        try
        {
            foreach (string language in new[] { "ru", "en" })
            foreach (string action in new[] { "repair", "reinstall", "force" })
            foreach (string health in new[] { "healthy", "missing", "partial", "disabled", "operation-error" })
            {
                preferences = new(language, true); ApplyPreferences(); DecorateNavigation();
                string[] expected = ["203.0.113.40", "198.51.100.20"];
                snapshot = HealthyFixture() with { Blacklist = expected, Firewall = HealthyFixture().Firewall with {
                    PermanentBlacklistRule = health is not ("missing" or "disabled"),
                    PermanentBlocked = health is "missing" or "disabled" ? [] : health == "partial" ? [expected[0]] : expected } };
                bool failed = health == "operation-error", attention = health is "missing" or "partial" or "disabled";
                actions.Report(failed ? UiActionPhase.Error : UiActionPhase.Success, "Recovery",
                    failed ? "Synthetic lifecycle failed" : RecoveryPresentation.SuccessMessage(action), "maintenance", action);
                Navigate("maintenance"); UpdateHeader(); RenderPage(); UpdateLayout();
                await Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
                if (actions.ForPage("maintenance").Phase != (failed ? UiActionPhase.Error : UiActionPhase.Success))
                    throw new InvalidOperationException("Protection overwrote recovery operation phase.");
                if (!Descendants<TextBlock>(PageHost).Any(x => x.Tag as string == "recovery-operation-result" && x.IsVisible &&
                    x.Text == (failed ? "Synthetic lifecycle failed" : RecoveryPresentation.SuccessMessage(action))))
                    throw new InvalidOperationException("Recovery operation result not visible independently.");
                if (Descendants<TextBlock>(PageHost).Any(x => x.Tag as string == "recovery-protection-result") != attention)
                    throw new InvalidOperationException("Independent protection warning is incorrect.");
                if (snapshot.Overall != (attention ? "ATTENTION" : "PROTECTED")) throw new InvalidOperationException("Protection status changed by operation result.");
                var additional = Descendants<Expander>(PageHost).Single(x => x.Name == "AdditionalRecovery");
                if (additional.IsExpanded || !((StackPanel)additional.Content).Children.OfType<Button>().Any(x => x.Tag as string == "reinstall"))
                    throw new InvalidOperationException("Healthy reinstall must remain a secondary action.");
                if (Descendants<Button>(PageHost).Single(x => x.Tag as string == "repair").IsEnabled)
                    throw new InvalidOperationException("Unnecessary repair enabled.");
                var delta = BlockCoverage.Compare(snapshot);
                if (!Descendants<TextBlock>(PageHost).Any(x => x.Tag as string == "block-delta-counts" &&
                    x.Text == L.Format("BlockDeltaCounts", "2", (health is "missing" or "disabled" ? 0 : health == "partial" ? 1 : 2).ToString(), delta.MissingCount!.Value.ToString())))
                    throw new InvalidOperationException("Block delta counters incorrect.");
                Descendants<Button>(PageHost).Single(x => x.Tag as string == "show-block-differences" && x.CommandParameter is FirewallCategory.PermanentBlacklist).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                UpdateLayout(); await Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
                if (attention)
                {
                    var table = Descendants<DataGrid>(PageHost).Single(x => x.Name == "BlockDifferenceTable");
                    if (table.Items.Count != delta.ExpectedCount || !table.IsVisible || table.Columns.Count != 4) throw new InvalidOperationException("Category expected/effective blocks not shown inline.");
                }
                if (action == "reinstall" && health == "missing") capture("recovery-success-protection-attention-" + language, this, 1);
                checks.Add(new { Check = "Recovery result separate from protection, inline delta, secondary reinstall", language, action, health });
            }
        }
        finally { snapshot = HealthyFixture(); actions.Report(UiActionPhase.Idle, "", "", "maintenance"); }
        return checks.ToArray();
    }
}
