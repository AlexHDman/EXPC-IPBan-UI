using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Shapes;

namespace EXPC.IPBanManager.App;

public partial class MainWindow
{
    private static TextBlock Glyph(string value, string color = "#04D6CD", double size = 22) => new()
    { Text = value, FontFamily = new FontFamily("Segoe MDL2 Assets"), FontSize = size, Foreground = Brush(color), VerticalAlignment = VerticalAlignment.Center };

    private bool navigationSizeHandlerAdded;
    private void DecorateNavigation()
    {
        string[] glyphs = ["\uE80F", "\uE896", "\uE83D", "\uE77B", "\uE72E", "\uE90F", "\uE713"];
        int index = 0;
        foreach (ListBoxItem item in Navigation.Items)
        {
            string label = L.Get("nav." + (string)item.Tag); item.ToolTip = label;
            var row = new DockPanel();
            var icon = Glyph(glyphs[index++], "#9FD0E1", 26); icon.Width = 40; DockPanel.SetDock(icon, Dock.Left); row.Children.Add(icon);
            if (startup.CanUseState && Core.ProtectionHealth.Issues(snapshot).Any(x => x.Page == (string)item.Tag))
            {
                var warning = new TextBlock { Text = "!", Foreground = Brush("#EABA60"), FontSize = 15, FontWeight = FontWeights.SemiBold, Margin = new(6, 0, 0, 0) };
                DockPanel.SetDock(warning, Dock.Right); row.Children.Add(warning);
                // Static indicators deliberately respect Reduced Motion without animation.
            }
            row.Children.Add(new TextBlock { Text = label.Replace(" / ", " /\n"), FontSize = 16, TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center });
            item.Padding = new Thickness(12, ActualHeight < 820 ? 9 : 15, 12, ActualHeight < 820 ? 9 : 15);
            item.Content = row;
        }
        if (navigationSizeHandlerAdded) return;
        navigationSizeHandlerAdded = true;
        SizeChanged += (_, _) =>
        {
            foreach (ListBoxItem item in Navigation.Items) item.Padding = new Thickness(12, ActualHeight < 820 ? 9 : 15, 12, ActualHeight < 820 ? 9 : 15);
        };
    }

    private void RenderMasterDashboard()
    {
        var composition = new Grid();
        composition.ColumnDefinitions.Add(new() { Width = new GridLength(2.1, GridUnitType.Star) });
        composition.ColumnDefinitions.Add(new() { Width = new GridLength(1, GridUnitType.Star) });
        var main = new StackPanel(); var side = new StackPanel(); Grid.SetColumn(side, 1);
        composition.Children.Add(main); composition.Children.Add(side);

        var system = new Grid();
        system.ColumnDefinitions.Add(new() { Width = new GridLength(1, GridUnitType.Star) });
        system.ColumnDefinitions.Add(new() { Width = new GridLength(185) });
        var details = CompactSystemRows(("IPBan Service", StatusPresentation.Service(snapshot)), (L.Get("UI160"), snapshot.Service.Startup),
            (L.Get("UI083"), snapshot.DisplayVersion), (L.Get("UI161"), StatusPresentation.Policy(snapshot)),
            (L.Get("nav.whitelist"), snapshot.Whitelist.Length.ToString()), (L.Get("UI162"), snapshot.Firewall.Readable ? snapshot.Firewall.Blocked.Length.ToString() : "—"),
            ("Firewall", StatusPresentation.Firewall(snapshot)));
        system.Children.Add(details);
        var hero = HeroStatus(); Grid.SetColumn(hero, 1); system.Children.Add(hero);
        main.Children.Add(Card(L.Get("UI163"), system, compact: true));

        var metrics = new UniformGrid { Columns = 3 };
        var policy = new StackPanel(); policy.Children.Add(Text(L.Get("HomeTimeline"), 17, "#A18BDF"));
        policy.Children.Add(Status(StatusPresentation.Policy(snapshot), 15));
        metrics.Children.Add(Card(L.Get("UI165"), policy, compact: true));
        var activity = new StackPanel(); activity.Children.Add(Text(snapshot.Telemetry.Failed4625, 28, "#4BCBDD"));
        activity.Children.Add(Text(L.Get("UI166"), 12, "#92ADB7"));
        metrics.Children.Add(Card(L.Get("UI167"), activity, compact: true));
        var host = new StackPanel(); host.Children.Add(Text("PID  " + snapshot.Telemetry.TermPid, 16));
        host.Children.Add(Text("Handles  " + snapshot.Telemetry.Handles, 12, "#92ADB7"));
        host.Children.Add(Text(L.Get("UI168"), 12, "#92ADB7"));
        foreach (var metricBody in new[] { policy, activity, host })
            foreach (TextBlock line in metricBody.Children) line.Margin = new Thickness(0, 1, 0, 3);
        metrics.Children.Add(Card(L.Get("UI169"), host, compact: true)); main.Children.Add(metrics);

        var lists = new Grid(); lists.ColumnDefinitions.Add(new() { Width = new GridLength(1.6, GridUnitType.Star) }); lists.ColumnDefinitions.Add(new() { Width = new GridLength(1, GridUnitType.Star) });
        var recent = new StackPanel();
        var recentGrid = new DataGrid { ItemsSource = snapshot.Recent.Take(4).ToArray(), Height = 151, FontSize = 13 };
        foreach (var field in new[] { (L.Get("UI170"), "Timestamp"), (L.Get("UI171"), "Address"), (L.Get("UI172"), "Duration") })
            recentGrid.Columns.Add(new DataGridTextColumn { Header = field.Item1, Binding = new Binding(field.Item2), Width = new DataGridLength(1, DataGridLengthUnitType.Star) });
        recent.Children.Add(recentGrid);
        lists.Children.Add(PreviewCard(L.Get("UI173"), L.Get("UI174"), "recent", recent));
        var whitelist = new StackPanel();
        var whiteGrid = new DataGrid { ItemsSource = snapshot.Whitelist.Take(4).Select(ip => new { Address = ip }).ToArray(), Height = 151, FontSize = 13 };
        whiteGrid.Columns.Add(new DataGridTextColumn { Header = L.Get("UI171"), Binding = new Binding("Address"), Width = new DataGridLength(1, DataGridLengthUnitType.Star) });
        whitelist.Children.Add(whiteGrid);
        var whiteCard = PreviewCard("Whitelist · " + snapshot.Whitelist.Length, L.Get("UI174"), "whitelist", whitelist); Grid.SetColumn(whiteCard, 1); lists.Children.Add(whiteCard); main.Children.Add(lists);

        var quick = new UniformGrid { Columns = 2 };
        quick.SizeChanged += (_, _) => { int columns = 2; if (quick.Columns != columns) quick.Columns = columns; };
        foreach (var item in new[] { ("\uE896", L.Get("UI020"), "install"), ("\uE83D", L.Get("UI165"), "profile"),
            ("\uE721", L.Get("UI078"), "check"), ("\uE77B", L.Get("nav.whitelist"), "whitelist"), ("\uE72E", L.Get("UI098"), "blocked"),
            ("\uE81C", L.Get("UI175"), "recent"), ("\uE72C", L.Get("UI107"), "update"), ("\uE90F", L.Get("UI176"), "recovery"),
            ("\uE9F9", L.Get("UI177"), "service"), ("\uE713", L.Get("UI178"), "settings") })
        {
            var button = new Button { Tag = "nav:" + item.Item3, Height = 52, Padding = new Thickness(9), Margin = new Thickness(0, 0, 6, 6), HorizontalContentAlignment = HorizontalAlignment.Stretch };
            var content = new Grid(); content.ColumnDefinitions.Add(new() { Width = GridLength.Auto }); content.ColumnDefinitions.Add(new() { Width = new GridLength(1, GridUnitType.Star) });
            var icon = Glyph(item.Item1); icon.Margin = new Thickness(0, 0, 8, 0); content.Children.Add(icon);
            var caption = new TextBlock { Text = item.Item2, FontSize = 13, TextWrapping = TextWrapping.Wrap }; Grid.SetColumn(caption, 1); content.Children.Add(caption);
            button.Content = content; button.Click += Action_Click; quick.Children.Add(button);
        }
        side.Children.Add(Card(L.Get("UI179"), quick));
        var next = DashboardPresentation.NextAction(snapshot, preset.Length);
        var guidance = new StackPanel(); guidance.Children.Add(Text(snapshot.Overall == "PROTECTED" ? L.Get("state.wizard.done") : next.Label, 19, snapshot.Overall == "PROTECTED" ? "#39E78C" : "#4BCBDD"));
        guidance.Children.Add(Text(next.Reason, 13, "#B0C6CE"));
        guidance.Children.Add(Action(snapshot.Overall == "PROTECTED" ? L.Get("UI026") : L.Get("UI180"), "nav:" + next.Page, style: "Primary"));
        side.Children.Add(Card(snapshot.Classification == Core.InstallationState.NOT_INSTALLED ? L.Get("UI181") : L.Get("UI182"), guidance));
        if (snapshot.Classification == Core.InstallationState.NOT_INSTALLED)
            guidance.Children.Insert(0, Text(L.Get("UI183"), 14, "#A18BDF"));
        PageHost.Children.Add(new ScrollViewer { Content = composition, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled });
    }

    private FrameworkElement HeroStatus()
    {
        var status = StatusPresentation.Overall(snapshot);
        var hero = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(12, 0, 0, 0) };
        var ring = new Grid { Width = 150, Height = 150 };
        ring.Children.Add(new Ellipse { Stroke = Brush(status.Color), StrokeThickness = 6, Fill = Brush("#061A1C"), Effect = new DropShadowEffect { Color = (Color)ColorConverter.ConvertFromString(status.Color), BlurRadius = 14, ShadowDepth = 0, Opacity = .22 } });
        var label = new StackPanel { VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center };
        var icon = Glyph("\uE83D", status.Color, 39); icon.HorizontalAlignment = HorizontalAlignment.Center; label.Children.Add(icon);
        var title = Text(snapshot.Overall, 22, status.Color); title.HorizontalAlignment = HorizontalAlignment.Center; title.FontWeight = FontWeights.SemiBold; label.Children.Add(title);
        var policy = Text(snapshot.PolicyValid ? L.Get("hero.policy") : L.Get("hero.status"), 12, "#B9D3DC"); policy.HorizontalAlignment = HorizontalAlignment.Center; label.Children.Add(policy);
        ring.Children.Add(label); hero.Children.Add(ring);
        var hint = Text(snapshot.Overall == "PROTECTED" ? L.Get("UI184") : L.Get("UI185"), 12, "#B9D3DC"); hint.TextAlignment = TextAlignment.Center; hint.Margin = new Thickness(0, 10, 0, 0); hero.ToolTip = hint.Text;
        return hero;
    }

    private Border PreviewCard(string title, string action, string destination, UIElement content)
    {
        var dock = new DockPanel();
        var header = new DockPanel { Margin = new Thickness(0, 0, 0, 6) };
        var link = CompactLink(action, destination); link.Margin = new Thickness(4, 0, 0, 0); DockPanel.SetDock(link, Dock.Right); header.Children.Add(link);
        header.Children.Add(Text(title, 16)); DockPanel.SetDock(header, Dock.Top); dock.Children.Add(header); dock.Children.Add(content);
        return new Border { Style = (Style)FindResource("Card"), Child = dock };
    }

    private Button CompactLink(string title, string pageName)
    {
        var button = new Button { Content = title, Tag = "nav:" + pageName, Padding = new Thickness(7, 3, 7, 3), Margin = new Thickness(0, 5, 0, 0), FontSize = 12, HorizontalAlignment = HorizontalAlignment.Right };
        button.Click += Action_Click; return button;
    }
    private StackPanel CompactSystemRows(params (string Key, StatusText Value)[] rows)
    {
        var panel = new StackPanel();
        foreach (var row in rows)
        {
            var grid = new Grid { Height = 21 };
            grid.ColumnDefinitions.Add(new() { Width = new GridLength(1, GridUnitType.Star) }); grid.ColumnDefinitions.Add(new() { Width = new GridLength(1.25, GridUnitType.Star) });
            grid.Children.Add(new TextBlock { Text = L.Display(row.Key), FontSize = 13, Foreground = Brush("#92ADB7") });
            var value = new TextBlock { Text = L.Display(row.Value.Text), FontSize = 13, Foreground = Brush(row.Value.Color), TextTrimming = TextTrimming.CharacterEllipsis, ToolTip = L.Display(row.Value.Text) }; Grid.SetColumn(value, 1); grid.Children.Add(value);
            panel.Children.Add(new Border { Child = grid, BorderBrush = Brush("#18383F"), BorderThickness = new Thickness(0, 0, 0, .5) });
        }
        return panel;
    }
}
