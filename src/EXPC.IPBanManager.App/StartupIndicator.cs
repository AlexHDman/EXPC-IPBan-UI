using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;

namespace EXPC.IPBanManager.App;

public sealed class StartupIndicator : Grid
{
    private readonly RotateTransform rotation = new();
    public StartupIndicator()
    {
        Width = Height = 24; Background = Brushes.Transparent;
        RenderTransform = rotation; RenderTransformOrigin = new Point(.5, .5);
        Children.Add(new Ellipse { Margin = new Thickness(3), Stroke = new SolidColorBrush(Color.FromRgb(74, 58, 29)), StrokeThickness = 2 });
        Children.Add(new System.Windows.Shapes.Path { Data = Geometry.Parse("M 12,3 A 9,9 0 1 1 3,12"), Stroke = new SolidColorBrush(Color.FromRgb(234, 186, 96)), StrokeThickness = 2.5, StrokeDashArray = new DoubleCollection { 2, 1 }, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round });
        Visibility = Visibility.Collapsed;
    }
    private bool reduced;
    public void SetActive(bool active, bool reducedMotion = false)
    {
        if (active == (Visibility == Visibility.Visible) && reduced == reducedMotion) return;
        reduced = reducedMotion;
        Visibility = active ? Visibility.Visible : Visibility.Collapsed;
        rotation.BeginAnimation(RotateTransform.AngleProperty, active && !reduced ? new DoubleAnimation(0, 360, TimeSpan.FromSeconds(1.2)) { RepeatBehavior = RepeatBehavior.Forever } : null);
    }
}
