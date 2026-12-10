using EXPC.IPBanManager.Core;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;

namespace EXPC.IPBanManager.App;

public partial class MainWindow
{
    private bool advancedRecovery;
    private void Attention_Click(object sender, RoutedEventArgs e)
    {
        if (!startup.CanUseState || executing || actions.IsBusy || actions.Pending != null) return;
        var issues = ProtectionHealth.Issues(snapshot);
        Navigate(issues.Length == 1 ? issues[0].Page : issues.Length > 1 ? "home" : "protection");
        RenderPage();
        if (issues.Length == 1) RevealSection(issues[0].Section);
    }

    private void RevealSection(string section)
    {
        Dispatcher.InvokeAsync(() => { UpdateLayout();
            Descendants<FrameworkElement>(PageHost).FirstOrDefault(x => x.Tag as string == "section:" + section)?.BringIntoView();
        }, System.Windows.Threading.DispatcherPriority.Loaded);
    }

    private UIElement IssueList()
    {
        var body = new StackPanel();
        foreach (var issue in ProtectionHealth.Issues(snapshot))
        {
            if (BlockDifferencePresentation.IsBlockIssue(issue.Code))
            {
                var comparison = new StackPanel(); comparison.Children.Add(Text("⚠ " + L.Get("issue." + issue.Code), 16, "#EABA60"));
                AppendBlockDifferences(comparison); body.Children.Add(comparison); continue;
            }
            var row = new DockPanel { Margin = new(0, 3, 0, 5) };
            var open = new Button { Content = L.Get("IssueOpen"), Style = (Style)FindResource("SecondaryCyanButton"), IsEnabled = !executing };
            open.Click += (_, _) => { Navigate(issue.Page); RenderPage(); RevealSection(issue.Section); };
            DockPanel.SetDock(open, Dock.Right); row.Children.Add(open);
            row.Children.Add(Text("⚠ " + L.Get("issue." + issue.Code), 14, "#EABA60")); body.Children.Add(row);
        }
        return body;
    }

    private bool RenderConsolidatedPage()
    {
        if (page is not ("protection" or "maintenance" or "system")) return false;
        var body = new StackPanel();
        if (page == "protection")
        {
            var checks = new StackPanel();
            checks.Children.Add(Rows((L.Get("ServiceTitle"), StatusPresentation.Service(snapshot)),
                ("IPBan", snapshot.DisplayVersion), (L.Get("ConfigTitle"), StatusPresentation.Config(snapshot)),
                ("Windows Firewall", StatusPresentation.Firewall(snapshot)),
                (L.Get("BlockRuleTitle"), StatusPresentation.BlockRule(snapshot)),
                (L.Get("TrustedCoverage"), StatusPresentation.WhitelistRule(snapshot)),
                (L.Get("EnforcementTitle"), EnforcementStatus())));
            AddActions(checks, Action(L.Get("UI078"), "refresh", style: "Primary"));
            checks.Children.Add(Status(StatusPresentation.Overall(snapshot), 18));
            if (!ProtectionHealth.Issues(snapshot).Any(x => BlockDifferencePresentation.IsBlockIssue(x.Code)))
            {
                var coverage = new StackPanel(); AppendBlockDifferences(coverage);
                if (coverage.Children.Count > 0) checks.Children.Add(new Expander { Header = L.Get("FirewallCoverageDetails"), Content = coverage });
            }
            var checkCard = Card(L.Get("ProtectionChecks"), checks); checkCard.Tag = "section:check"; body.Children.Add(checkCard);
            var policy = new StackPanel();
            policy.Children.Add(Status(StatusPresentation.Policy(snapshot), 24));
            policy.Children.Add(PolicyTimeline());
            policy.Children.Add(Text(L.Get("PolicySequence"), 17, "#BE9AFF"));
            policy.Children.Add(Text(L.Get("PolicyPersistence"), 14, "#92ADB7"));
            if (!snapshot.PolicyValid) policy.Children.Add(Text(L.Get(snapshot.ConfigValid ? "issue.PROFILE_INACTIVE" : "issue.CONFIG_INVALID"), 14, "#EABA60"));
            if (!snapshot.PolicyValid && snapshot.PolicyMismatchKeys.Length > 0)
                policy.Children.Add(Text(L.Get("PolicyMismatchKeys") + ": " + string.Join(", ", snapshot.PolicyMismatchKeys), 13, "#EABA60"));
            AddActions(policy, Action(L.Get(snapshot.PolicyValid ? "PolicyReapply" : "UI033"), "do-profile", true, "VioletButton"));
            stepView = Text(string.Join("\n", operationSteps), 13);
            policy.Children.Add(new Expander { Header = L.Get("UI077"), Content = stepView, IsExpanded = actions.IsBusy && actions.Current.Action == "do-profile" });
            var policyCard = Card(L.Get("PolicyTitle"), policy); policyCard.Style = (Style)FindResource("PolicyCard"); policyCard.Tag = "section:policy"; body.Children.Add(policyCard);
            if (ProtectionHealth.Issues(snapshot).Length > 0) body.Children.Add(IssueList());
        }
        else if (page == "maintenance")
        {
            var update = new StackPanel();
            update.Children.Add(VersionTile("EXPC IPBan Manager", "v" + typeof(App).Assembly.GetName().Version!.ToString(3), new(L.Get("ManagerCurrent"), StatusTone.Pass)));
            update.Children.Add(VersionTile(L.Get("ServiceTitle"), HeaderPresentation.Version(snapshot), StatusPresentation.Service(snapshot)));
            update.Children.Add(Text(L.Get("ManagerUpdateLocal"), 14, "#92ADB7"));
            update.Children.Add(Text(UpdateMessage(), 14));
            update.Children.Add(VersionManagementPanel());
            AddActions(update, Action(L.Get("UI106"), "latest", style: "SecondaryCyanButton"));
            if (available != null && Versions.Decision(snapshot.Version, available.Version) == "UPDATE AVAILABLE")
                update.Children.Add(Action(L.Get("UI107"), "do-update", true, "Primary"));
            body.Children.Add(Card(L.Get("nav.update"), update));
            var recovery = new StackPanel(); var advice = RecoveryPresentation.Describe(snapshot);
            recovery.Children.Add(Status(advice.Summary, 19));
            RenderRecoveryFeedback(recovery);
            if (RecoveryPresentation.BlockNotice(snapshot) is { } notice)
                recovery.Children.Add(Text(notice.Reason + " " + notice.Next, 14, "#EABA60"));
            AddActions(recovery, Action(L.Get("UI115"), "refresh", style: "SecondaryCyanButton"));
            var additional = new StackPanel();
            foreach (var option in advice.Options.Where(x => !x.Danger))
            {
                var target = snapshot.Classification == InstallationState.HEALTHY && option.Action == "reinstall" ? additional : recovery;
                target.Children.Add(Action(option.Label, option.Action, true, advice.RecommendationAction == option.Action ? "Primary" : null));
                if (option.Enabled) target.Children.Add(Text(option.Reason, 13, "#92ADB7"));
            }
            if (additional.Children.Count > 0) recovery.Children.Add(new Expander { Name = "AdditionalRecovery", Header = L.Get("RecoveryAdditionalActions"), Content = additional });
            var danger = new StackPanel();
            danger.Children.Add(Text(L.Get("DangerExplanation"), 14, "#EABA60"));
            AddActions(danger, Action("Force Reinstall", "force", true, "Danger", false), Action(L.Get("state.remove"), "do-remove", true, "Danger", false));
            var advanced = new Expander { Name = "AdvancedRecovery", Header = L.Get("DangerZone"), Content = danger,
                IsExpanded = advancedRecovery || actions.Pending != null || actions.ForPage(page).Phase == UiActionPhase.Error, Margin = new(0, 12, 0, 0) };
            advanced.Expanded += (_, _) => advancedRecovery = true; advanced.Collapsed += (_, _) => advancedRecovery = false;
            recovery.Children.Add(advanced); var recoveryCard = Card(L.Get("nav.recovery"), recovery);
            recoveryCard.Tag = "section:recovery"; body.Children.Add(recoveryCard);
        }
        else
        {
            var service = new StackPanel(); service.Children.Add(Status(StatusPresentation.Service(snapshot), 28));
            service.Children.Add(Text(L.Get("service.help"), 14, "#92ADB7"));
            service.Children.Add(Rows((L.Get("UI108"), snapshot.Service.Startup), (L.Get("UI083"), snapshot.DisplayVersion)));
            bool running = snapshot.Service.State == "Running";
            var activeServiceAction = Action(L.Get(running ? "UI109" : "UI110"), "do-service", true, running ? "MutedDangerButton" : "PrimaryEmeraldButton");
            var inactiveServiceAction = new Button { Content = L.Get(running ? "UI110" : "UI109"), IsEnabled = false, MinHeight = 44,
                Style = (Style)FindResource(running ? "PrimaryEmeraldButton" : "MutedDangerButton"), ToolTip = L.Display(running ? "RUNNING" : "STOPPED") };
            var serviceActions = new StackPanel { Margin = new(0, 18, 0, 0), HorizontalAlignment = HorizontalAlignment.Left };
            serviceActions.Children.Add(running ? inactiveServiceAction : activeServiceAction);
            serviceActions.Children.Add(running ? activeServiceAction : inactiveServiceAction);
            serviceActions.Children.Add(Action(L.Get("state.restart"), "do-restart", true, "VioletButton"));
            foreach (var control in serviceActions.Children.OfType<FrameworkElement>()) control.MinWidth = 260;
            service.Children.Add(serviceActions); AddActions(service);
            var serviceCard = Card(L.Get("ServiceTitle"), service); serviceCard.Tag = "section:service"; body.Children.Add(serviceCard);
            var settings = new StackPanel(); RenderPreferences(settings); body.Children.Add(Card(L.Get("nav.settings"), settings));
        }
        var blocks = body.Children.Cast<FrameworkElement>().ToArray(); body.Children.Clear();
        var layout = new Grid(); layout.RowDefinitions.Add(new() { Height = new(1, GridUnitType.Star) });
        layout.RowDefinitions.Add(new() { Height = GridLength.Auto });
        layout.Children.Add(BalancedCards(blocks[0], blocks[1], "PairedCards"));
        var extra = new StackPanel(); foreach (var block in blocks.Skip(2)) extra.Children.Add(block);
        Grid.SetRow(extra, 1); layout.Children.Add(extra);
        PageHost.Children.Add(Card(PageTitle(), FillViewport(layout, 430), pageHero: true));
        return true;
    }

    private StatusText EnforcementStatus()
    {
        var result = ProtectionHealth.Enforcement(snapshot);
        return new(L.Get("issue." + result.Reason), result.State == EnforcementState.Enforced ? StatusTone.Pass :
            result.State == EnforcementState.Ready ? StatusTone.Value : StatusTone.Warning);
    }

    private void RenderProtectionDashboard()
    {
        var body = new StackPanel();
        if (ProtectionHealth.Issues(snapshot).Length > 0) body.Children.Add(Card(L.Get("AttentionOpen"), IssueList()));
        var metrics = new WrapPanel();
        var activity = snapshot.Activity; bool fresh = activity.Fresh(DateTimeOffset.UtcNow);
        if (fresh && activity.FailedLogins.HasValue) AddMetric(L.Get("FailedLoginMetric"), activity.FailedLogins);
        if (fresh && activity.UniqueSources.HasValue) AddMetric(L.Get("UniqueSourceMetric"), activity.UniqueSources);
        if (ProtectionHealth.Enforcement(snapshot).ActiveBlocks is { } activeCount) AddMetric(L.Get("ActiveBlockMetric"), activeCount);
        if (fresh && activity.NewBans.HasValue) AddMetric(L.Get("NewBlockMetric"), activity.NewBans);
        body.Children.Add(metrics);
        body.Children.Add(Text(L.Get("MetricScope"), 13, "#92ADB7"));
        var enforcement = new StackPanel(); enforcement.Children.Add(Status(EnforcementStatus(), 19));
        if (activity.LastBan.HasValue) enforcement.Children.Add(Text(L.Get("LastBanMetric") + ": " + activity.LastBan.Value.ToLocalTime().ToString("g"), 14));
        if (activity.ObservedAt.HasValue) enforcement.Children.Add(Text(L.Get("ObservedAt") + ": " + activity.ObservedAt.Value.ToLocalTime().ToString("T"), 13, "#92ADB7"));
        body.Children.Add(Card(L.Get("EnforcementTitle"), enforcement));
        var feed = new StackPanel();
        foreach (var evidence in activity.Events.Take(6))
        {
            bool currentBan = snapshot.CurrentBans.Active(DateTimeOffset.Now).Any(b => b.Address == evidence.Address);
            bool covered = snapshot.Firewall.BlockRule && AddressCoverage.Covers(evidence.Address, snapshot.Firewall.Blocked) && snapshot.Firewall.ScopeVerified;
            string color = currentBan && !covered ? "#D77780" : evidence.Stage switch { ActivityStage.Threshold => "#A18BDF", ActivityStage.Ban => "#A18BDF",
                ActivityStage.Unblocked => "#4BCBDD", _ => "#EABA60" };
            string label = L.Get("activity." + evidence.Stage);
            if (evidence.Count.HasValue) label += " · " + evidence.Count + (snapshot.PolicyValid ? " / 6" : "");
            // An IPBan log decision is historical evidence. Only a current rule confirms application.
            if (ProtectionHealth.Enforcement(snapshot).State == EnforcementState.Enforced && covered)
            { label += " · " + L.Get("activity.FirewallApplied"); color = "#39E78C"; }
            else if (currentBan && !covered) label += " · " + L.Get("issue.DYNAMIC_ENFORCEMENT_MISSING");
            feed.Children.Add(Text(evidence.At.ToLocalTime().ToString("HH:mm:ss") + "  " + evidence.Address + "  " + label, 14, color));
        }
        if (activity.Events.Length == 0) feed.Children.Add(Text(L.Get("ActivityUnavailable"), 14, "#92ADB7"));
        if (!fresh || !activity.SecurityComplete || !activity.NativeComplete) feed.Children.Add(Text(L.Get("ActivityIncomplete"), 13, "#92ADB7"));
        body.Children.Add(Card(L.Get("ActivityTitle"), feed));
        PageHost.Children.Add(new ScrollViewer { Content = body, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled });

        void AddMetric(string title, int? value)
        {
            var content = Text(value?.ToString() ?? "—", 28, value.HasValue ? "#4BCBDD" : "#92ADB7");
            var card = Card(title, content, compact: true); card.Width = 225; metrics.Children.Add(card);
        }
    }
}
