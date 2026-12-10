using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;

namespace EXPC.IPBanManager.App;

public partial class MainWindow
{
    private ScrollViewer FillViewport(FrameworkElement content, double minimum)
    {
        var scroll = new ScrollViewer { Content = content, VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };
        scroll.SizeChanged += (_, e) => content.MinHeight = Math.Max(minimum, e.NewSize.Height - 2);
        return scroll;
    }

    private UIElement BalancedCards(FrameworkElement first, FrameworkElement second, string name)
    {
        bool sideBySide = page == "home" ? ActualWidth >= 1350 : FunctionalWidth >= 1100;
        var grid = new Grid { Name = name };
        if (sideBySide)
        {
            grid.ColumnDefinitions.Add(new() { Width = new(1, GridUnitType.Star) });
            grid.ColumnDefinitions.Add(new() { Width = new(1, GridUnitType.Star) });
            Grid.SetColumn(second, 1);
        }
        else
        {
            grid.RowDefinitions.Add(new() { Height = GridLength.Auto });
            grid.RowDefinitions.Add(new() { Height = GridLength.Auto }); Grid.SetRow(second, 1);
        }
        first.VerticalAlignment = second.VerticalAlignment = VerticalAlignment.Stretch;
        first.MinHeight = second.MinHeight = sideBySide ? 0 : 360;
        grid.Children.Add(first); grid.Children.Add(second);
        return grid;
    }

    private Border VersionTile(string name, string version, StatusText status)
    {
        var body = new StackPanel();
        body.Children.Add(Text(name, 20));
        var value = Text(version, 34, version == "—" ? "#EABA60" : "#73E3B1"); value.FontWeight = FontWeights.SemiBold;
        body.Children.Add(value); body.Children.Add(Status(status, 16));
        var tile = new Border { Style = (Style)FindResource("SuccessCard"), Child = body, Padding = new Thickness(14), Margin = new(0, 0, 0, 12) };
        return tile;
    }

    private UIElement PolicyTimeline()
    {
        var timeline = new UniformGrid { Columns = 2, Rows = 2, Margin = new(0, 12, 0, 12) };
        for (int i = 0; i < 4; i++)
        {
            var body = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            var value = Text(L.Get("policy.value." + i), 32, "#BE9AFF"); value.FontWeight = FontWeights.SemiBold;
            body.Children.Add(value); body.Children.Add(Text(L.Get("policy.label." + i), 15, "#CCBFEB"));
            timeline.Children.Add(new Border { Style = (Style)FindResource("PolicyCard"), Child = body, MinHeight = 105, Padding = new(14) });
        }
        return timeline;
    }
}
