using EXPC.IPBanManager.Core;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;

namespace EXPC.IPBanManager.App;

public partial class MainWindow
{
    private void RenderVisualDashboard()
    {
        var layout = new Grid();
        layout.RowDefinitions.Add(new() { Height = GridLength.Auto });
        layout.RowDefinitions.Add(new() { Height = GridLength.Auto });
        layout.RowDefinitions.Add(new() { Height = new(1, GridUnitType.Star) });
        layout.RowDefinitions.Add(new() { Height = GridLength.Auto });
        var activity = snapshot.Activity; bool fresh = activity.Fresh(DateTimeOffset.UtcNow);
        var metrics = new UniformGrid { Columns = ActualWidth < 1350 ? 2 : 4, Name = "DashboardMetrics" };
        AddMetric("FailedLoginMetric", fresh ? activity.FailedLogins : null, "\uE9D9", "#EABA60", "#251E16");
        AddMetric("UniqueSourceMetric", fresh ? activity.UniqueSources : null, "\uE716", "#BD91F5", "#211633");
        AddMetric("ActiveBlockMetric", ProtectionHealth.Enforcement(snapshot).ActiveBlocks, "\uE72E", "#D7798A", "#2D1522");
        AddMetric("NewBlockMetric", fresh ? activity.NewBans : null, "\uE7C1", "#E4936A", "#2D1B19");
        layout.Children.Add(metrics);
        var scope = Text(L.Get("MetricScope"), 14, "#A0BAC7"); Grid.SetRow(scope, 1); layout.Children.Add(scope);
        var system = new StackPanel();
        system.Children.Add(Rows((L.Get("ServiceTitle"), StatusPresentation.Service(snapshot)),
            (L.Get("UI083"), snapshot.DisplayVersion), (L.Get("PolicyTitle"), StatusPresentation.Policy(snapshot)),
            ("Windows Firewall", StatusPresentation.Firewall(snapshot)), (L.Get("ConfigTitle"), StatusPresentation.Config(snapshot)),
            (L.Get("TrustedCoverage"), snapshot.Whitelist.Length.ToString())));
        system.Children.Add(Status(EnforcementStatus(), 19));
        if (activity.LastBan.HasValue) system.Children.Add(Text(L.Get("LastBanMetric") + ": " + activity.LastBan.Value.ToLocalTime().ToString("g"), 15));
        if (activity.ObservedAt.HasValue) system.Children.Add(Text(L.Get("ObservedAt") + ": " + activity.ObservedAt.Value.ToLocalTime().ToString("T"), 14, "#A0BAC7"));
        var systemBody = new Grid();
        systemBody.RowDefinitions.Add(new() { Height = new(1, GridUnitType.Star) });
        systemBody.RowDefinitions.Add(new() { Height = GridLength.Auto });
        systemBody.Children.Add(system);
        var systemActions = new StackPanel(); Grid.SetRow(systemActions, 1); systemBody.Children.Add(systemActions);
        var actionRow = new Grid { Margin = new(0, 8, 0, 0) };
        actionRow.ColumnDefinitions.Add(new() { Width = new(1, GridUnitType.Star) });
        actionRow.ColumnDefinitions.Add(new() { Width = GridLength.Auto });
        actionRow.Children.Add(Action(L.Get("UI093"), "refresh", style: "SecondaryCyanButton"));
        systemActions.Children.Add(actionRow);
        pageStatus = new ActionStatusView { Margin = new(0, 3, 0, 8), Visibility = Visibility.Collapsed }; systemActions.Children.Add(pageStatus);
        confirmationHost = new StackPanel(); systemActions.Children.Add(confirmationHost);
        var feed = new StackPanel();
        foreach (var evidence in activity.Events.Take(8))
        {
            bool current = snapshot.CurrentBans.Active(DateTimeOffset.Now).Any(b => b.Address == evidence.Address);
            bool covered = snapshot.Firewall.BlockRule && AddressCoverage.Covers(evidence.Address, snapshot.Firewall.Blocked) && snapshot.Firewall.ScopeVerified;
            string color = current && !covered ? "#D77780" : evidence.Stage switch
            { ActivityStage.Threshold or ActivityStage.Ban => "#BD91F5", ActivityStage.Unblocked => "#4BCBDD", _ => "#EABA60" };
            string label = L.Get("activity." + evidence.Stage);
            if (evidence.Count.HasValue) label += " · " + evidence.Count + (snapshot.PolicyValid ? " / 6" : "");
            if (ProtectionHealth.Enforcement(snapshot).State == EnforcementState.Enforced && covered)
            { label += " · " + L.Get("activity.FirewallApplied"); color = "#39E78C"; }
            else if (current && !covered) label += " · " + L.Get("issue.DYNAMIC_ENFORCEMENT_MISSING");
            var row = new StackPanel { Margin = new(0, 6, 0, 8) };
            row.Children.Add(Text(evidence.At.ToLocalTime().ToString("HH:mm:ss") + "   " + evidence.Address, 17, color));
            row.Children.Add(Text(label, 16, color));
            feed.Children.Add(new Border { Child = row, BorderBrush = Brush("#20505A"), BorderThickness = new(0, 0, 0, 1) });
        }
        if (activity.Events.Length == 0) feed.Children.Add(Text(L.Get("ActivityUnavailable"), 16, "#A0BAC7"));
        if (!fresh || !activity.SecurityComplete || !activity.NativeComplete) feed.Children.Add(Text(L.Get("ActivityIncomplete"), 14, "#A0BAC7"));
        var openLog = new Button { Content = L.Get("OpenLog"), Style = (Style)FindResource("SecondaryCyanButton"), HorizontalAlignment = HorizontalAlignment.Left };
        openLog.Click += OpenLog_Click; feed.Children.Add(openLog);
        var systemCard = Card(L.Get("UI163"), systemBody); systemCard.Name = "SystemStatusCard";
        var pair = BalancedCards(systemCard, Card(L.Get("ActivityTitle"), feed), "DashboardPair");
        Grid.SetRow(pair, 2); layout.Children.Add(pair);
        var bottom = new StackPanel();
        if (ProtectionHealth.Issues(snapshot).Length > 0) bottom.Children.Add(Card(L.Get("AttentionOpen"), IssueList()));
        Grid.SetRow(bottom, 3); layout.Children.Add(bottom);
        PageHost.Children.Add(FillViewport(layout, 500));

        void AddMetric(string key, int? value, string glyph, string accent, string tint)
        {
            var cell = new Grid { MinHeight = 155 };
            cell.RowDefinitions.Add(new() { Height = GridLength.Auto }); cell.RowDefinitions.Add(new() { Height = new(1, GridUnitType.Star) });
            var heading = new DockPanel(); var icon = Glyph(glyph, accent, 32); icon.Margin = new(0, 0, 12, 0);
            DockPanel.SetDock(icon, Dock.Left); heading.Children.Add(icon); heading.Children.Add(Text(L.Get(key), 20)); cell.Children.Add(heading);
            var number = Text(value?.ToString() ?? "—", 40, value.HasValue ? accent : "#A0BAC7");
            number.FontWeight = FontWeights.SemiBold; number.VerticalAlignment = VerticalAlignment.Center; number.Margin = new(42, 12, 0, 4);
            Grid.SetRow(number, 1); cell.Children.Add(number);
            metrics.Children.Add(new Border { Style = (Style)FindResource("Card"), Child = cell, BorderBrush = Brush(accent),
                Background = new LinearGradientBrush((Color)ColorConverter.ConvertFromString(tint), (Color)ColorConverter.ConvertFromString("#06121F"), 45) });
        }
    }
}
