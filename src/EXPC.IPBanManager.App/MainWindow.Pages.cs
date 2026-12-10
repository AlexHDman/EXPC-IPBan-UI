using EXPC.IPBanManager.Core;
using EXPC.IPBanManager.Infrastructure.Windows;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;

namespace EXPC.IPBanManager.App;

public partial class MainWindow
{
    private static Brush Brush(string color) => new SolidColorBrush((Color)ColorConverter.ConvertFromString(color));
    private static void SetStatus(TextBlock target, StatusText status) { target.Text = L.Display(status.Text); target.Foreground = Brush(status.Color); }
    private TextBlock Text(string value, double size = 14, string? color = null) => new()
    {
        Text = L.Display(value), FontSize = Math.Max(14, size), Foreground = color == null ? Foreground : Brush(color),
        TextWrapping = TextWrapping.Wrap, Margin = new(0, 3, 0, 5)
    };
    private TextBlock Status(StatusText status, double size = 13) => Text(status.Text, size, status.Color);
    private Border Card(string title, UIElement body, bool compact = false, bool pageHero = false, UIElement? headerAction = null)
    {
        var panel = new DockPanel();
        var caption = new TextBlock { Text = title, Style = (Style)FindResource("Caption") };
        if (pageHero) { caption.FontSize = 26; caption.Margin = new Thickness(0, 0, 0, 14); }
        if (compact) { caption.Margin = new Thickness(0, 0, 0, 4); caption.TextWrapping = TextWrapping.Wrap; }
        var heading = new DockPanel();
        if (headerAction != null) { DockPanel.SetDock(headerAction, Dock.Right); heading.Children.Add(headerAction); }
        heading.Children.Add(caption); DockPanel.SetDock(heading, Dock.Top); panel.Children.Add(heading);
        panel.Children.Add(body);
        var card = new Border { Style = (Style)FindResource("Card"), Child = panel };
        if (compact) card.Padding = new Thickness(16);
        return card;
    }
    private StackPanel Rows(params (string Key, StatusText Value)[] rows)
    {
        var panel = new StackPanel();
        foreach (var row in rows)
        {
            var grid = new Grid { Margin = new(0, 6, 0, 6), MinHeight = 32 };
            grid.ColumnDefinitions.Add(new() { Width = new GridLength(1, GridUnitType.Star) });
            grid.ColumnDefinitions.Add(new() { Width = new GridLength(1.35, GridUnitType.Star) });
            grid.Children.Add(Text(row.Key, 15, "#A0BAC7"));
            var value = Status(row.Value, 16); Grid.SetColumn(value, 1); grid.Children.Add(value); panel.Children.Add(grid);
        }
        return panel;
    }
    private UIElement Action(string title, string tag, bool mutation = false, string? style = null, bool showReason = true)
    {
        string effective = tag is "add-white" or "remove-white" && targetIndex == 0
            ? tag == "add-white" ? "add-preset" : "remove-preset" : tag;
        string reason = actions.Pending != null ? L.Get("UI070") :
            mutation ? Unavailable(effective) : actions.IsBusy ? L.Get("UI071") : "";
        var button = new Button { Content = L.Display(title), Tag = tag, MinHeight = 44, VerticalAlignment = VerticalAlignment.Top, IsEnabled = reason.Length == 0, HorizontalAlignment = HorizontalAlignment.Left };
        button.Style = (Style)FindResource(style ?? "NeutralButton");
        if (tag == "import-preset") AccentMotion.SetIsEnabled(button, !preferences.ReducedMotion && SystemParameters.ClientAreaAnimation);
        button.Click += Action_Click;
        if (reason.Length == 0) return button;
        button.ToolTip = reason; ToolTipService.SetShowOnDisabled(button, true);
        if (!showReason) return button;
        var column = new StackPanel { MaxWidth = 370, Margin = new(0, 0, 12, 0), HorizontalAlignment = HorizontalAlignment.Left };
        column.Children.Add(button);
        if (actions.Pending == null) column.Children.Add(Text(reason, 12, "#92ADB7"));
        return column;
    }
    private void AddActions(StackPanel body, params UIElement[] buttons)
    {
        var row = new WrapPanel { Margin = new(0, 8, 0, 0) };
        foreach (var button in buttons) row.Children.Add(button);
        body.Children.Add(row);
        pageStatus = new ActionStatusView { Margin = new(0, 3, 0, 8), Visibility = Visibility.Collapsed };
        body.Children.Add(pageStatus);
        confirmationHost = new StackPanel(); body.Children.Add(confirmationHost);
    }
    private TextBox AddressInput()
    {
        input = new TextBox { Name = "IPv4Input", Text = drafts.GetValueOrDefault(page, ""), MinHeight = 38, MinWidth = 200,
            HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Left,
            VerticalContentAlignment = VerticalAlignment.Center, FontSize = 16, Padding = new Thickness(10, 5, 10, 5), Margin = new(0, 6, 0, 4),
            ToolTip = L.Get("UI072"), IsEnabled = !actions.IsBusy, MaxLength = 64 };
        return input;
    }
    private void RenderPage()
    {
        if (PageHost == null) return;
        UpdateOperationalLayout();
        string? selected = renderedPage == page ? (table?.SelectedItem as AddressRow)?.Address : null;
        renderedPage = page;
        PageHost.Children.Clear(); table = null; input = null; whitelistTarget = null; pageStatus = null; confirmationHost = null; stepView = null;
        if (!startup.CanUseState) { RenderStartup(); UpdateActionViews(); return; }
        if (page == "home") { RenderDashboard(); UpdateActionViews(); return; }
        if (RenderConsolidatedPage()) { UpdateActionViews(); return; }
        var body = new StackPanel();
        UIElement? fill = null;
        UIElement? headerAction = null;
        body.Children.Add(Text(PageDescription(), 14, "#AFC8D1"));
        switch (page)
        {
            case "install":
                body.Children.Add(Status(StatusPresentation.Installation(snapshot), 21));
                body.Children.Add(Text(L.Get("UI073"), 13, "#92ADB7"));
                var availability = InstallPresentation.Availability(snapshot);
                if (!availability.Enabled)
                {
                    var explanation = new StackPanel { Name = "InstallUnavailableNotice" };
                    explanation.Children.Add(Text(L.Get(snapshot.Classification == InstallationState.HEALTHY ? "InstallNotRequired" : "InstallUnavailable"), 19, "#EABA60"));
                    explanation.Children.Add(Text(availability.Reason, 16));
                    explanation.Children.Add(Text(availability.Next, 15, "#A0BAC7"));
                    explanation.Children.Add(Action(L.Get("InstallCheckAgain"), "refresh", style: "SecondaryCyanButton"));
                    body.Children.Add(new Border { Child = explanation, BorderBrush = Brush("#977C3D"), BorderThickness = new(1), Padding = new(14), CornerRadius = new(6), Margin = new(0, 6, 0, 10) });
                }
                if (snapshot.Reboot.Classification == RebootClassification.Soft && !snapshot.Reboot.AffectsIPBan)
                    body.Children.Add(Text(L.Get("RebootSoftNotice"), 15, "#EABA60"));
                AddActions(body, Action(L.Get("UI020"), "do-install", true, "Primary", showReason: availability.Enabled));
                fill = InstallationGuide();
                break;
            case "profile":
                body.Children.Add(Status(StatusPresentation.Policy(snapshot), 21));
                body.Children.Add(Text(L.Get("UI074"), 24, "#A18BDF"));
                body.Children.Add(Text(L.Get("UI075"), 14));
                body.Children.Add(Text(L.Get("UI076"), 12, "#92ADB7"));
                AddActions(body, Action(L.Get("UI033"), "do-profile", true, "Primary"));
                stepView = Text(string.Join("\n", operationSteps), 12);
                body.Children.Add(new Expander { Header = L.Get("UI077"), Foreground = Foreground,
                    IsExpanded = actions.IsBusy && actions.Current.Action == "do-profile",
                    Visibility = operationSteps.Count > 0 || actions.IsBusy ? Visibility.Visible : Visibility.Collapsed, Content = stepView });
                fill = PolicyGuide();
                break;
            case "check":
                var checkButton = (Button)Action(L.Get("UI078"), "refresh", style: "Primary", showReason: false);
                checkButton.MinHeight = 30; checkButton.Height = 30; checkButton.Margin = new Thickness(0); checkButton.Padding = new Thickness(10, 4, 10, 4); headerAction = checkButton;
                var columns = new Grid(); columns.ColumnDefinitions.Add(new() { Width = new GridLength(1, GridUnitType.Star) }); columns.ColumnDefinitions.Add(new() { Width = new GridLength(1, GridUnitType.Star) });
                var files = Rows((L.Get("UI079"), StatusPresentation.Installation(snapshot)), (L.Get("UI080"), StatusPresentation.Service(snapshot)),
                    (L.Get("UI081"), new StatusText(snapshot.ProcessExists ? "●" : "—", snapshot.ProcessExists ? StatusTone.Active : StatusTone.Neutral)), (L.Get("UI082"), StatusPresentation.Folder(snapshot)),
                    ("EXE", StatusPresentation.Executable(snapshot)), ("Config", StatusPresentation.ConfigFile(snapshot)),
                    ("XML", StatusPresentation.Config(snapshot)), ("SQLite", StatusPresentation.Sqlite(snapshot)), (L.Get("UI083"), snapshot.DisplayVersion));
                var protection = Rows(("6-24-30", StatusPresentation.Policy(snapshot)), (L.Get("nav.whitelist"), snapshot.Whitelist.Length.ToString()),
                    ("Blacklist", snapshot.Blacklist.Length.ToString()), ("Firewall", StatusPresentation.Firewall(snapshot)),
                    ("Whitelist rule", StatusPresentation.WhitelistRule(snapshot)), ("Block rule", StatusPresentation.BlockRule(snapshot)),
                    (L.Get("UI084"), StatusPresentation.Reboot(snapshot)), ("Installer", StatusPresentation.Installer(snapshot)), (L.Get("UI085"), StatusPresentation.ProbeError(snapshot)));
                CompactDiagnosticRows(files); CompactDiagnosticRows(protection);
                columns.Children.Add(Card(L.Get("UI086"), files, compact: true)); var right = Card(L.Get("UI087"), protection, compact: true); Grid.SetColumn(right, 1); columns.Children.Add(right);
                fill = columns;
                break;
            case "whitelist":
                body.Children.Add(Text(L.Get("UI088"), 12, "#92ADB7"));
                if (presetError.Length > 0) body.Children.Add(Text("⚠ " + presetError, 12, "#EABA60"));
                var targetRow = new DockPanel();
                targetRow.Children.Add(Text(L.Get("UI089"), 12));
                whitelistTarget = new ComboBox { ItemsSource = new[] { L.Get("UI090"), "⚙  IPBan config" }, SelectedIndex = targetIndex,
                    Width = 200, HorizontalAlignment = HorizontalAlignment.Left, IsEnabled = !actions.IsBusy, Margin = new(0, 4, 0, 0) };
                whitelistTarget.SelectionChanged += (_, _) => { SaveDraft(); RenderPage(); };
                targetRow.Children.Add(whitelistTarget);
                targetRow.VerticalAlignment = VerticalAlignment.Center;
                var fileActions = new WrapPanel { HorizontalAlignment = HorizontalAlignment.Right };
                fileActions.Children.Add(Action(L.Get("TrustedLoad"), "import-preset", true, "TrustedImportButton", showReason: false));
                fileActions.Children.Add(Action(L.Get("TrustedSave"), "export-preset", true, "TrustedExportButton", showReason: false));
                fileActions.HorizontalAlignment = HorizontalAlignment.Left;
                var addressRow = new Grid();
                addressRow.ColumnDefinitions.Add(new() { Width = GridLength.Auto });
                addressRow.ColumnDefinitions.Add(new() { Width = new GridLength(1, GridUnitType.Star) });
                addressRow.Children.Add(targetRow);
                var addressInput = AddressInput(); addressInput.Margin = new(12, 6, 0, 4);
                Grid.SetColumn(addressInput, 1); addressRow.Children.Add(addressInput); body.Children.Add(addressRow);
                AddActions(body, Action(L.Get("UI091"), "add-white", true, "PrimaryEmeraldButton"), Action(L.Get("UI092"), "remove-white", true, "MutedDangerButton"),
                    Action(L.Get("UI093"), "refresh", style: "VioletButton"), Action(L.Get("UI094"), "apply-preset", true, "GoldButton"));
                body.Children.Add(fileActions);
                foreach (var actionButton in Descendants<Button>(body).Concat(fileActions.Children.OfType<Button>())) actionButton.MinWidth = 172;
                foreach (var actionButton in fileActions.Children.OfType<Button>()) actionButton.MinWidth = 230;
                table = AddressTable(AddressPresentation.Whitelist(snapshot, preset)); fill = table;
                break;
            case "blocked":
                body.Children.Clear(); // Enforcement replaces the generic description instead of adding height.
                body.Children.Add(Status(EnforcementStatus(), 18));
                if (!snapshot.Firewall.Readable) body.Children.Add(Text(L.Get("UI096"), 16));
                var manual = new StackPanel { MaxWidth = 760, HorizontalAlignment = HorizontalAlignment.Left };
                manual.Children.Add(Text(L.Get("UI097"), 19));
                var manualControls = new WrapPanel(); var manualInput = AddressInput(); manualInput.Width = 270; manualInput.Margin = new(0, 0, 10, 8);
                manualControls.Children.Add(manualInput); manualControls.Children.Add(Action(L.Get("UI098"), "do-unban", true, "PrimaryEmeraldButton"));
                manualControls.Children.Add(Action(L.Get("UI093"), "refresh", style: "VioletButton")); manual.Children.Add(manualControls);
                body.Children.Add(manual); AddActions(body);
                var activeHeader = new DockPanel(); var unbanSelected = Action(L.Get("UI099"), "unban-selected", true, "SecondaryCyanButton", showReason: false);
                DockPanel.SetDock(unbanSelected, Dock.Right); activeHeader.Children.Add(unbanSelected);
                activeHeader.Children.Add(Text(L.Get("UI100"), 18)); body.Children.Add(activeHeader);
                table = AddressTable(AddressPresentation.Blocked(snapshot), true);
                var activeContent = new DockPanel();
                if (snapshot.Firewall.Readable && CurrentBanState.VisibleAddresses(snapshot, DateTimeOffset.Now).Length == 0)
                {
                    var empty = Text(L.Get("issue.NO_CURRENT_BLOCKS"), 16, "#A0BAC7"); DockPanel.SetDock(empty, Dock.Top); activeContent.Children.Add(empty);
                }
                activeContent.Children.Add(table);
                var historyContent = new DockPanel();
                var caveat = Text(L.Get("ActivityIncomplete"), 14, "#A0BAC7"); DockPanel.SetDock(caveat, Dock.Top); historyContent.Children.Add(caveat);
                historyContent.Children.Add(RecentTable(200));
                var blockTabs = new TabControl { Name = "BlockSections", MinHeight = 230, FontSize = 16 };
                blockTabs.Items.Add(new TabItem { Header = L.Get("ActiveBlocksTab"), Content = activeContent });
                blockTabs.Items.Add(new TabItem { Header = L.Get("RecentBlocksTab"), Content = historyContent }); fill = blockTabs;
                blockTabs.SelectedIndex = showBlockHistory ? 1 : 0;
                blockTabs.SelectionChanged += (_, e) => { if (ReferenceEquals(e.Source, blockTabs)) { showBlockHistory = blockTabs.SelectedIndex == 1; UpdateOperationalLayout(); } };
                table.SelectionChanged += (_, _) => { if (input != null && table.SelectedItem is AddressRow row && ConfigDocument.IsIPv4(row.Address)) input.Text = row.Address; };
                if (snapshot.Blacklist.Length > 0) body.Children.Add(Text("⚠ " + L.Get("PermanentBlacklist") + ": " + snapshot.Blacklist.Length + L.Get("UI102"), 13, "#EABA60"));
                break;
            case "recent":
                if (!snapshot.Activity.NativeComplete) body.Children.Add(Text(L.Get("ActivityIncomplete"), 13, "#92ADB7"));
                AddActions(body, Action(L.Get("UI093"), "refresh", style: "Primary"));
                fill = RecentTable(200);
                if (snapshot.Recent.Length == 0) body.Children.Add(Text(L.Get("UI103"), 13, "#92ADB7"));
                break;
            case "update":
                body.Children.Add(Rows((L.Get("UI104"), snapshot.DisplayVersion), (L.Get("UI105"), available == null ? "—" : Versions.Display(available.Version))));
                body.Children.Add(Text(UpdateMessage(), 16, "#92ADB7"));
                AddActions(body, Action(L.Get("UI106"), "latest", style: "Primary"));
                if (available != null && Versions.Decision(snapshot.Version, available.Version) == "UPDATE AVAILABLE")
                    body.Children.Insert(2, Action(L.Get("UI107"), "do-update", true, "Primary"));
                break;
            case "service":
                body.Children.Add(Status(StatusPresentation.Service(snapshot), 26));
                body.Children.Add(Rows((L.Get("UI108"), snapshot.Service.Startup)));
                AddActions(body, Action(snapshot.Service.State == "Running" ? L.Get("UI109") : L.Get("UI110"), "do-service", true,
                    snapshot.Service.State == "Running" ? "Danger" : "Primary"), Action(L.Get("state.restart"), "do-restart", true, "VioletButton"));
                body.Children.Add(Text(L.Get("service.help"), 14, "#92ADB7"));
                break;
            case "recovery":
                var advice = RecoveryPresentation.Describe(snapshot);
                if (RecoveryPresentation.BlockNotice(snapshot) is { } notice)
                {
                    var explanation = new StackPanel();
                    explanation.Children.Add(Text("⚠  " + notice.Title, 18, "#EABA60"));
                    explanation.Children.Add(Text(L.Get("UI111") + notice.Reason, 13));
                    explanation.Children.Add(Text(L.Get("UI113") + notice.Next, 13));
                    body.Children.Add(new Border { Background = Brush("#282319"), BorderBrush = Brush("#977C3D"), BorderThickness = new(1), CornerRadius = new(5), Padding = new(10), Margin = new(0, 0, 0, 4), Child = explanation, ToolTip = notice.Status });
                }
                else body.Children.Add(Status(advice.Summary, 20));
                if (advice.RecommendationAction.Length > 0)
                {
                    body.Children.Add(Text(L.Get("UI114") + L.Display(advice.RecommendationLabel), 13, "#4BCBDD"));
                }
                AddActions(body, Action(L.Get("UI115"), "refresh"), Action(L.Get("state.remove"), "do-remove", true, "Danger", false));
                if (RecoveryPresentation.BlockNotice(snapshot) != null)
                {
                    var blockedOptions = new WrapPanel();
                    foreach (var option in advice.Options) blockedOptions.Children.Add(Action(option.Label, option.Action, true, option.Danger ? "Danger" : null, false));
                    body.Children.Add(blockedOptions); break;
                }
                var recoveryOptions = new System.Windows.Controls.Primitives.UniformGrid { Columns = 3, Margin = new(0, 4, 0, 0) };
                foreach (var option in advice.Options)
                {
                    var row = new StackPanel();
                    row.Children.Add(Action(option.Label, option.Action, true,
                        option.Danger ? "Danger" : advice.RecommendationAction == option.Action ? "Primary" : null,
                        showReason: RecoveryPresentation.BlockNotice(snapshot) == null));
                    if (option.Enabled) row.Children.Add(Text(option.Reason, 12, "#92ADB7"));
                    recoveryOptions.Children.Add(Card(option.Action == "repair" ? L.Get("UI116") : option.Action == "reinstall" ? L.Get("UI117") : L.Get("UI118"), row, compact: true));
                }
                body.Children.Add(recoveryOptions);
                break;
            case "settings":
                RenderPreferences(body);
                break;
        }
        var layout = new Grid();
        layout.RowDefinitions.Add(new() { Height = GridLength.Auto });
        layout.RowDefinitions.Add(new() { Height = new GridLength(1, GridUnitType.Star) });
        layout.Children.Add(body);
        if (fill != null) { Grid.SetRow(fill, 1); layout.Children.Add(fill); }
        // Keep destructive confirmation on the actual page. Only that temporary expanded content
        // scrolls at minimum size; the ordinary workspace and its tables retain bounded sizing.
        bool compactPage = ActualHeight < 1000 || page == "install";
        if (compactPage) { layout.MinHeight = 530; if (table != null) table.Height = 220; }
        var pageCard = Card("◈  " + PageTitle(), layout, pageHero: true, headerAction: headerAction);
        // Scroll the caption and padding with the page on small desktops. Keeping them
        // outside the viewport can leave less than one input row at 200% DPI.
        UIElement content = compactPage || actions.Pending?.Request.Page == page || actions.ForPage(page).Phase == UiActionPhase.Error
            ? new ScrollViewer { Content = pageCard, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled }
            : pageCard;
        PageHost.Children.Add(content);
        if (selected != null && table?.ItemsSource is AddressRow[] addresses)
            table.SelectedItem = addresses.FirstOrDefault(row => row.Address == selected);
        UpdateActionViews();
    }

    private string PageDescription() => page switch
    {
        "install" => L.Get("UI119"),
        "profile" => L.Get("UI120"),
        "check" => L.Get("UI121"),
        "whitelist" => L.Get("UI122"),
        "blocked" => L.Get("UI123"),
        "recent" => L.Get("UI124"),
        "update" => L.Get("UI125"),
        "service" => L.Get("UI126"),
        "recovery" => L.Get("UI127"),
        "settings" => L.Get("UI128"),
        _ => ""
    };

    private string PageTitle() => Navigation.Items.Cast<ListBoxItem>().FirstOrDefault(x => (string)x.Tag == page)?.ToolTip?.ToString() ?? "EXPC";
    private string UpdateMessage() => available == null ? L.Get("UI129") : Versions.Decision(snapshot.Version, available.Version) switch
    {
        "UPDATE AVAILABLE" => L.Get("UI130"),
        "UP TO DATE" => L.Get("UI131"),
        _ => Versions.Decision(snapshot.Version, available.Version)
    };

    private void RenderDashboard() => RenderVisualDashboard();

    private static void CompactDiagnosticRows(StackPanel rows)
    {
        foreach (Grid row in rows.Children)
        {
            row.Height = 20; row.Margin = new Thickness(0);
            foreach (TextBlock text in row.Children) { text.Margin = new Thickness(0); text.TextWrapping = TextWrapping.NoWrap; text.TextTrimming = TextTrimming.CharacterEllipsis; text.ToolTip = text.Text; }
        }
    }

    private UIElement InstallationGuide()
    {
        var steps = new System.Windows.Controls.Primitives.UniformGrid { Name = "InstallationStages", Columns = FunctionalWidth >= 1200 ? 3 : 2, Margin = new Thickness(0, 12, 0, 0) };
        string[] destinations = ["check", "install", "whitelist", "profile", "check", "home"];
        for (int i = 0; i < destinations.Length; i++)
        {
            var state = InstallPresentation.Stage(i, snapshot, startup.CanUseState, actions.Current);
            var status = InstallPresentation.Status(state);
            var content = new StackPanel { VerticalAlignment = VerticalAlignment.Top };
            var number = Text((i + 1).ToString("00"), 26, "#BE9AFF"); number.FontWeight = FontWeights.SemiBold;
            content.Children.Add(number); content.Children.Add(Text(L.Get("wizard." + i), 18));
            content.Children.Add(Status(status, 15));
            if (i == 0) content.Children.Add(Text(L.Get("InstallPrerequisiteOnly"), 13, "#A0BAC7"));
            content.Children.Add(Text(L.Get("StepDescription." + i), 14, "#A0BAC7"));
            var button = new Button { Content = content, Tag = "nav:" + destinations[i], HorizontalContentAlignment = HorizontalAlignment.Stretch,
                Style = (Style)FindResource(state == InstallStageState.Pass ? "PrimaryEmeraldButton" : "VioletButton"), MinHeight = 164,
                Padding = new Thickness(18), ToolTip = L.Get("wizard.open") };
            button.Click += Action_Click; steps.Children.Add(button);
        }
        return steps;
    }

    private UIElement PolicyGuide()
    {
        var rules = new System.Windows.Controls.Primitives.UniformGrid { Columns = 4, Margin = new Thickness(0, 12, 0, 0) };
        for (int i = 0; i < 4; i++)
        {
            var content = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            content.Children.Add(Text(L.Get("policy.value." + i), 24, "#A18BDF"));
            content.Children.Add(Text(L.Get("policy.label." + i), 13));
            rules.Children.Add(new Border { Style = (Style)FindResource("Card"), BorderBrush = Brush("#615180"), Child = content });
        }
        var space = new Grid(); space.Children.Add(rules);
        // The same complete rule is already shown in the hero; hide the duplicate diagram in compact windows.
        space.SizeChanged += (_, args) => rules.Visibility = args.NewSize.Height < 120 ? Visibility.Hidden : Visibility.Visible;
        return space;
    }

    private DataGrid AddressTable(AddressRow[] addresses, bool blocked = false)
    {
        var grid = new DataGrid { MinHeight = 100, FontSize = 16, RowHeight = 38, ItemsSource = addresses, HorizontalAlignment = HorizontalAlignment.Stretch };
        var addressStyle = new Style(typeof(TextBlock));
        addressStyle.Setters.Add(new Setter(TextBlock.TextWrappingProperty, TextWrapping.NoWrap));
        addressStyle.Setters.Add(new Setter(TextBlock.TextTrimmingProperty, TextTrimming.None));
        addressStyle.Setters.Add(new Setter(TextBlock.MarginProperty, new Thickness(8, 0, 8, 0)));
        addressStyle.Setters.Add(new Setter(TextBlock.VerticalAlignmentProperty, VerticalAlignment.Center));
        addressStyle.Setters.Add(new Setter(ToolTipProperty, new Binding("Address")));
        grid.Columns.Add(new DataGridTextColumn { Header = L.Get("IPAddress"), Binding = new Binding("Address"), ElementStyle = addressStyle,
            Width = new DataGridLength(1, DataGridLengthUnitType.Star), MinWidth = 200 });
        var stateStyle = new Style(typeof(TextBlock));
        stateStyle.Setters.Add(new Setter(TextBlock.ForegroundProperty, new Binding("Color")));
        grid.Columns.Add(new DataGridTextColumn { Header = L.Get("State"), Binding = new Binding("State"), ElementStyle = stateStyle, Width = 145 });
        if (blocked) grid.Columns.Add(new DataGridTextColumn { Header = L.Get("Duration"), Binding = new Binding("Detail"), Width = new DataGridLength(1, DataGridLengthUnitType.Star) });
        var rowStyle = new Style(typeof(DataGridRow)); rowStyle.Setters.Add(new Setter(ToolTipProperty, new Binding("Detail"))); grid.RowStyle = rowStyle;
        return grid;
    }
    private DataGrid RecentTable(int count)
    {
        var grid = new DataGrid { MinHeight = 100, FontSize = 15, RowHeight = 36, ItemsSource = snapshot.Recent.Take(count).ToArray() };
        foreach (var field in new[] { (L.Get("UI132"), "Timestamp", 160d), ("IP", "Address", 155d), (L.Get("Count"), "Count", 60d), (L.Get("Duration"), "Duration", 100d), (L.Get("Action"), "Action", 100d) })
            grid.Columns.Add(new DataGridTextColumn { Header = field.Item1, Binding = new Binding(field.Item2), MinWidth = field.Item3, Width = new DataGridLength(1, DataGridLengthUnitType.Star) });
        return grid;
    }
}
