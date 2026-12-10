using EXPC.IPBanManager.Core;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;

namespace EXPC.IPBanManager.App;

public partial class MainWindow
{
    private void RenderRecoveryFeedback(StackPanel body)
    {
        var operation = actions.ForPage("maintenance");
        if (operation.Action is "repair" or "reinstall" or "force" && operation.Phase is UiActionPhase.Success or UiActionPhase.Error)
        {
            var result = Text(operation.Message, 16, operation.Color);
            result.Tag = "recovery-operation-result"; body.Children.Add(result);
        }
        if (snapshot.Classification != InstallationState.HEALTHY) return;
        var issues = ProtectionHealth.Issues(snapshot);
        if (issues.Length > 0)
        {
            var warning = Text(L.Get("RecoveryProtectionAttention"), 16, "#EABA60");
            warning.Tag = "recovery-protection-result"; body.Children.Add(warning);
            foreach (var issue in issues)
                body.Children.Add(Text(L.Get("issue." + issue.Code), 13, "#EABA60"));
        }
        AppendBlockDifferences(body);
    }

    private string lastCoverageDiagnostic = "";
    private void AppendBlockDifferences(StackPanel body)
    {
        foreach (var delta in BlockCoverage.All(snapshot))
            if (BlockDifferencePresentation.HasDetails(delta)) AppendCategoryDifferences(body, delta);
    }

    private void AppendCategoryDifferences(StackPanel body, BlockCoverageDelta delta)
    {
        bool confirmed = snapshot.Firewall.Enabled && delta.CoverageComplete == true;
        body.Children.Add(Text((confirmed ? "✓ " : "⚠ ") + L.Get("FirewallCategory." + delta.Category), 16, confirmed ? "#60D7A1" : "#EABA60"));
        body.Children.Add(Text(delta.RuleFamily, 12, "#92ADB7"));
        var counts = Text(L.Format("BlockDeltaCounts", Count(delta.ExpectedCount), Count(delta.EffectiveCount), Count(delta.MissingCount)), 14);
        counts.Tag = "block-delta-counts"; body.Children.Add(counts);
        var counters = new System.Windows.Controls.Primitives.UniformGrid { Columns = 3, Margin = new(0, 8, 0, 8) };
        foreach (var metric in new[] { ("ExpectedBlockLabel", delta.ExpectedCount, "#A6C8DB"), ("EffectiveBlockLabel", delta.EffectiveCount, "#60D7A1"), ("MissingBlockLabel", delta.MissingCount, "#EABA60") })
        {
            var cell = new StackPanel(); cell.Children.Add(Text(L.Get(metric.Item1), 14, "#A0BAC7"));
            var number = Text(Count(metric.Item2), 30, metric.Item3); number.FontWeight = FontWeights.SemiBold; cell.Children.Add(number);
            counters.Children.Add(cell);
        }
        body.Children.Add(counters);
        body.Children.Add(Text(L.Get("BlockSetSemantics"), 14, "#A0BAC7"));
        if (!BlockDifferencePresentation.IsConsistent(delta))
        {
            body.Children.Add(Text(L.Get("BlockCountReview"), 15, "#EABA60"));
            string diagnostic = $"Coverage UI diagnostic: {delta.Category}; inconsistent sets/counts; expected={delta.ExpectedCount}; effective={delta.EffectiveCount}; missing={delta.MissingCount}";
            if (diagnostic != lastCoverageDiagnostic) { manager.Log("WARNING", diagnostic); lastCoverageDiagnostic = diagnostic; }
        }
        if (delta.Reason.Length > 0) body.Children.Add(Text(L.Get("issue." + delta.Reason), 13, "#92ADB7"));
        if (!BlockDifferencePresentation.HasDetails(delta)) return; // Never render a dead details action.

        var details = new StackPanel { Visibility = Visibility.Collapsed, Margin = new(0, 4, 0, 8) };
        var show = new Button { Content = L.Get("ShowBlockDifferences"), Tag = "show-block-differences", CommandParameter = delta.Category, Style = (Style)FindResource("GoldButton"), HorizontalAlignment = HorizontalAlignment.Left };
        show.Click += (_, _) =>
        {
            if (details.Visibility == Visibility.Visible) { details.Visibility = Visibility.Collapsed; return; }
            details.Children.Clear();
            if (delta.Missing is { Length: 0 }) details.Children.Add(Text(L.Get("NoMissingBlocks"), 13));
            {
                var rows = delta.Expected.Concat(delta.Effective ?? []).Distinct(StringComparer.OrdinalIgnoreCase).Select(ip =>
                    new BlockDifferenceRow(ip, delta.ExpectedKnown ? delta.Expected.Contains(ip) ? "✓" : "—" : "?",
                        delta.Effective == null ? "?" : AddressCoverage.Covers(ip, delta.Effective) ? "✓" : "—", delta.RuleFamily)).ToArray();
                var grid = new DataGrid { Name = "BlockDifferenceTable", Tag = delta.Category, ItemsSource = rows, Height = 160, MinWidth = 0,
                    HorizontalScrollBarVisibility = ScrollBarVisibility.Auto };
                grid.Columns.Add(new DataGridTextColumn { Header = L.Get("BlockAddressExpression"), Binding = new Binding(nameof(BlockDifferenceRow.Address)), Width = new DataGridLength(1, DataGridLengthUnitType.Star), MinWidth = 150 });
                grid.Columns.Add(new DataGridTextColumn { Header = L.Get("ExpectedBlockLabel"), Binding = new Binding(nameof(BlockDifferenceRow.Expected)), Width = DataGridLength.Auto });
                grid.Columns.Add(new DataGridTextColumn { Header = L.Get("EffectiveBlockLabel"), Binding = new Binding(nameof(BlockDifferenceRow.Effective)), Width = DataGridLength.Auto });
                grid.Columns.Add(new DataGridTextColumn { Header = L.Get("RuleFamily"), Binding = new Binding(nameof(BlockDifferenceRow.Family)), Width = DataGridLength.Auto });
                details.Children.Add(grid);
            }
            details.Visibility = Visibility.Visible;
            Dispatcher.InvokeAsync(() => details.BringIntoView(), System.Windows.Threading.DispatcherPriority.Loaded);
        };
        body.Children.Add(show); body.Children.Add(details);
        static string Count(int? value) => value?.ToString() ?? "—";
    }

    private sealed record BlockDifferenceRow(string Address, string Expected, string Effective, string Family);
}
