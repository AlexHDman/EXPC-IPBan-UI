using EXPC.IPBanManager.App;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Markup;
using System.Windows.Media;
using System.Xml.Linq;
using Xunit;

namespace EXPC.IPBanManager.Tests;

public class ThemeRegressionTests
{
    internal static void Sta(Action action)
    {
        Exception? error = null;
        var thread = new Thread(() => { try { action(); } catch (Exception ex) { error = ex; } });
        thread.SetApartmentState(ApartmentState.STA); thread.Start();
        Assert.True(thread.Join(TimeSpan.FromSeconds(20)), "WPF test timed out.");
        if (error != null) System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(error).Throw();
    }

    internal static ResourceDictionary Theme()
    {
        var app = XDocument.Load(System.IO.Path.Combine(AppContext.BaseDirectory, "AppTheme.xaml"));
        XNamespace wpf = "http://schemas.microsoft.com/winfx/2006/xaml/presentation";
        var dictionary = new XElement(wpf + "ResourceDictionary",
            new XAttribute(XNamespace.Xmlns + "x", "http://schemas.microsoft.com/winfx/2006/xaml"),
            new XAttribute(XNamespace.Xmlns + "local", "clr-namespace:EXPC.IPBanManager.App;assembly=EXPC.IPBanManager.Tests"),
            app.Root!.Element(wpf + "Application.Resources")!.Elements());
        return (ResourceDictionary)XamlReader.Parse(dictionary.ToString());
    }

    internal static IEnumerable<T> Visuals<T>(DependencyObject root) where T : DependencyObject
    {
        if (root is T match) yield return match;
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
            foreach (var item in Visuals<T>(VisualTreeHelper.GetChild(root, i))) yield return item;
    }

    [Fact]
    public void NavigationChromeNeverUsesSystemLightDisabledBackground() => Sta(() =>
    {
        var resources = Theme();
        var nav = new ListBox { Width = 196, Height = 500 };
        nav.Resources.MergedDictionaries.Add(resources);
        nav.Style = (Style)resources[typeof(ListBox)];
        nav.Items.Add(new ListBoxItem { Content = "Home" });
        nav.SelectedIndex = 0;
        foreach (bool enabled in new[] { true, false, true })
        {
            nav.IsEnabled = enabled;
            nav.ApplyTemplate(); nav.Measure(new Size(196, 500)); nav.Arrange(new Rect(0, 0, 196, 500)); nav.UpdateLayout();
            var chrome = Visuals<Border>(nav).First();
            var brush = Assert.IsType<SolidColorBrush>(chrome.Background);
            Assert.True(brush.Color.A == 0 || brush.Color.R < 80 && brush.Color.G < 100 && brush.Color.B < 110,
                $"Navigation IsEnabled={enabled}; actual template chrome={brush.Color}; source={DependencyPropertyHelper.GetValueSource(chrome, Border.BackgroundProperty).BaseValueSource}");
        }
    });

    [Fact]
    public void NavigationInputGateBlocksInputWithoutChangingEnabledStateOrChrome() => Sta(() =>
    {
        var navigation = Styled(new ListBox { Width = 196, Height = 500 });
        navigation.Items.Add(new ListBoxItem { Content = "Home" });
        navigation.Items.Add(new ListBoxItem { Content = "Service" });
        navigation.SelectedIndex = 1;
        Layout(navigation);
        var originalBackground = navigation.Background;
        var originalChrome = SurfaceColors(navigation);
        bool originalHitTest = navigation.IsHitTestVisible;
        bool originalFocusable = navigation.Focusable;
        var originalTab = KeyboardNavigation.GetTabNavigation(navigation);
        var originalControlTab = KeyboardNavigation.GetControlTabNavigation(navigation);
        var originalDirectional = KeyboardNavigation.GetDirectionalNavigation(navigation);

        foreach (bool blocked in new[] { true, true, false, false, true, false })
        {
            NavigationInputGate.Apply(navigation, blocked);
            Layout(navigation);
            Assert.True(navigation.IsEnabled);
            Assert.Same(originalBackground, navigation.Background);
            Assert.Equal(originalChrome, SurfaceColors(navigation));
            Assert.Equal(1, navigation.SelectedIndex);
            Assert.Equal(blocked ? false : originalHitTest, navigation.IsHitTestVisible);
            Assert.Equal(blocked ? false : originalFocusable, navigation.Focusable);
            Assert.Equal(blocked ? KeyboardNavigationMode.None : originalTab, KeyboardNavigation.GetTabNavigation(navigation));
            Assert.Equal(blocked ? KeyboardNavigationMode.None : originalControlTab, KeyboardNavigation.GetControlTabNavigation(navigation));
            Assert.Equal(blocked ? KeyboardNavigationMode.None : originalDirectional, KeyboardNavigation.GetDirectionalNavigation(navigation));
        }
    });

    [Fact]
    public void NavigationInputGateDoesNotEnableAnIndependentlyDisabledControl() => Sta(() =>
    {
        var navigation = Styled(new ListBox { IsEnabled = false });
        foreach (bool blocked in new[] { true, false, true, false })
        {
            NavigationInputGate.Apply(navigation, blocked);
            Assert.False(navigation.IsEnabled);
        }
    });

    [Theory]
    [InlineData("TextBox")]
    [InlineData("ComboBox")]
    [InlineData("ListBox")]
    [InlineData("TabControl")]
    [InlineData("DataGrid")]
    public void ActualControlChromeStaysDarkWhenSelectedAndDisabled(string kind) => Sta(() =>
    {
        var control = Styled(CreateControl(kind));
        foreach (bool enabled in new[] { true, false, true })
        {
            control.IsEnabled = enabled;
            Layout(control);
            AssertDark(control.Background, kind + " control background");
            var surfaces = SurfaceBackgrounds(control).ToArray();
            Assert.NotEmpty(surfaces);
            foreach (var surface in surfaces)
                AssertDark(surface.Background, $"{kind}, IsEnabled={enabled}, {surface.Name}");
            AssertSelected(control);
        }
    });

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ProgressTrackStaysDarkWhileIndicatorRetainsSemanticAccent(bool indeterminate) => Sta(() =>
    {
        var progress = Styled(new ProgressBar { IsIndeterminate = indeterminate, Value = 40, Height = 8 });
        foreach (bool enabled in new[] { true, false, true })
        {
            progress.IsEnabled = enabled;
            Layout(progress);
            var track = Assert.IsType<Grid>(progress.Template.FindName("PART_Track", progress));
            AssertDark(track.Background, "ProgressBar track");
            var indicator = Assert.IsType<Border>(progress.Template.FindName(indeterminate ? "IndeterminateBar" : "PART_Indicator", progress));
            Assert.Equal(Visibility.Visible, indicator.Visibility);
            Assert.Equal(Assert.IsType<SolidColorBrush>(progress.Foreground).Color,
                Assert.IsType<SolidColorBrush>(indicator.Background).Color);
        }
    });

    [Theory]
    [InlineData(Orientation.Horizontal)]
    [InlineData(Orientation.Vertical)]
    public void ScrollbarTravelAndPageCommandsMatchItsOrientation(Orientation orientation) => Sta(() =>
    {
        var scrollbar = Styled(new ScrollBar
        {
            Orientation = orientation, Minimum = 0, Maximum = 100, ViewportSize = 20,
            Width = orientation == Orientation.Horizontal ? 320 : 9,
            Height = orientation == Orientation.Horizontal ? 9 : 240
        });
        Layout(scrollbar);
        var track = Assert.IsType<Track>(scrollbar.Template.FindName("PART_Track", scrollbar));
        bool horizontal = orientation == Orientation.Horizontal;
        Assert.Equal(!horizontal, track.IsDirectionReversed);
        Assert.Same(horizontal ? ScrollBar.PageLeftCommand : ScrollBar.PageUpCommand, track.DecreaseRepeatButton.Command);
        Assert.Same(horizontal ? ScrollBar.PageRightCommand : ScrollBar.PageDownCommand, track.IncreaseRepeatButton.Command);
        var start = track.Thumb.TransformToAncestor(scrollbar).Transform(new Point());
        scrollbar.Value = 70;
        Layout(scrollbar);
        var end = track.Thumb.TransformToAncestor(scrollbar).Transform(new Point());
        Assert.True(horizontal ? end.X > start.X : end.Y > start.Y,
            $"{orientation} thumb must advance in reading direction: {start} -> {end}.");
        foreach (var repeat in new[] { track.DecreaseRepeatButton, track.IncreaseRepeatButton })
        {
            Assert.Equal(0, Assert.IsType<SolidColorBrush>(repeat.Background).Color.A);
            foreach (var border in Visuals<Border>(repeat))
                Assert.Equal(0, Assert.IsType<SolidColorBrush>(border.Background).Color.A);
        }
    });

    private static T Styled<T>(T control) where T : Control
    {
        var resources = Theme();
        control.BeginInit();
        control.Resources.MergedDictionaries.Add(resources);
        control.Style = (Style)resources[control.GetType()];
        control.EndInit();
        return control;
    }

    private static Control CreateControl(string kind)
    {
        switch (kind)
        {
            case "TextBox":
                var text = new TextBox { Text = "Synthetic text only" };
                text.Select(0, 9);
                return text;
            case "ComboBox":
                return new ComboBox { ItemsSource = new[] { "Private preset", "IPBan config" }, SelectedIndex = 1 };
            case "ListBox":
                return new ListBox { ItemsSource = new[] { "Home", "Service" }, SelectedIndex = 1 };
            case "TabControl":
                var tabs = new TabControl();
                tabs.Items.Add(new TabItem { Header = "Status", Content = new TextBlock { Text = "Synthetic status" } });
                tabs.Items.Add(new TabItem { Header = "Details", Content = new TextBlock { Text = "Synthetic details" } });
                tabs.SelectedIndex = 1;
                return tabs;
            case "DataGrid":
                var rows = new[] { new ThemeTestRow("Synthetic status"), new ThemeTestRow("Synthetic operation") };
                var grid = new DataGrid { ItemsSource = rows, SelectedItem = rows[1] };
                grid.Columns.Add(new DataGridTextColumn { Header = "Status", Binding = new Binding(nameof(ThemeTestRow.Label)) });
                return grid;
            default: throw new ArgumentOutOfRangeException(nameof(kind));
        }
    }

    private static void AssertSelected(Control control)
    {
        switch (control)
        {
            case TextBox text: Assert.Equal("Synthetic", text.SelectedText); break;
            case ComboBox combo: Assert.Equal(1, combo.SelectedIndex); break;
            case ListBox list: Assert.Equal(1, list.SelectedIndex); break;
            case TabControl tabs: Assert.Equal(1, tabs.SelectedIndex); break;
            case DataGrid grid: Assert.Equal(1, grid.SelectedIndex); break;
        }
    }

    private static void Layout(Control control)
    {
        control.ApplyTemplate();
        control.Measure(new Size(320, 240));
        control.Arrange(new Rect(0, 0, 320, 240));
        control.UpdateLayout();
    }

    private static IEnumerable<(string Name, Brush? Background)> SurfaceBackgrounds(DependencyObject root)
    {
        foreach (var border in Visuals<Border>(root))
            yield return ($"Border {border.Name}", border.Background);
        foreach (var grid in Visuals<Grid>(root))
            yield return ($"Grid {grid.Name}", grid.Background);
    }

    private static string[] SurfaceColors(DependencyObject root) => SurfaceBackgrounds(root)
        .Select(surface => surface.Name + ":" + surface.Background).ToArray();

    private static void AssertDark(Brush? brush, string surface)
    {
        if (brush == null) return; // A transparent child inherits the explicitly tested dark outer chrome.
        var solid = Assert.IsType<SolidColorBrush>(brush);
        double luminance = 0.2126 * solid.Color.R + 0.7152 * solid.Color.G + 0.0722 * solid.Color.B;
        Assert.True(solid.Color.A == 0 || luminance < 128,
            $"{surface} exposes light background {solid.Color} (luminance {luminance:F1}).");
    }

    public sealed record ThemeTestRow(string Label);
}
