using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace EXPC.IPBanManager.App;

// Inspect actual instantiated templates, not screenshot pixel coordinates or theme assumptions.
internal static class ThemeRuntimeAudit
{
    internal static IReadOnlyList<string> LightSurfaces(DependencyObject root)
    {
        var result = new List<string>();
        Visit(root);
        return result;
        void Visit(DependencyObject node)
        {
            if (node is UIElement element && (!element.IsVisible || element.Opacity <= 0)) return;
            Brush? background = node switch
            {
                Border border => border.Background,
                Panel panel => panel.Background,
                Control control => control.Background,
                _ => null
            };
            if (background is SolidColorBrush solid && solid.Color.A > 200 &&
                solid.Color.R > 175 && solid.Color.G > 175 && solid.Color.B > 175)
                result.Add(node.GetType().Name + "/" + (node as FrameworkElement)?.Name + "=" + solid.Color);
            for (int i = 0; i < VisualTreeHelper.GetChildrenCount(node); i++) Visit(VisualTreeHelper.GetChild(node, i));
        }
    }
}
