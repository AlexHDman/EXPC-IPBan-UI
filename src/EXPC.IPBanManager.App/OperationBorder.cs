using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace EXPC.IPBanManager.App;

// Only the operation currently running is animated. No layout or backend side effects.
public sealed class OperationBorder : Border
{
    private static readonly DependencyProperty PhaseProperty = DependencyProperty.Register("Phase", typeof(double), typeof(OperationBorder), new FrameworkPropertyMetadata(0d, FrameworkPropertyMetadataOptions.AffectsRender));
    private bool active, reduced;
    public void SetActive(bool value, bool reducedMotion)
    {
        if (active == value && reduced == reducedMotion) return;
        active = value; reduced = reducedMotion;
        BeginAnimation(PhaseProperty, active && !reduced ? new DoubleAnimation(0, 1, TimeSpan.FromSeconds(4)) { RepeatBehavior = RepeatBehavior.Forever } : null);
        InvalidateVisual();
    }
    protected override void OnRender(DrawingContext dc)
    {
        base.OnRender(dc);
        if (!active || ActualWidth < 3 || ActualHeight < 3) return;
        var pen = new Pen(new SolidColorBrush(Color.FromRgb(161, 139, 223)), 1.25);
        var rectangle = new Rect(1, 1, ActualWidth - 2, ActualHeight - 2);
        if (reduced) { dc.DrawRoundedRectangle(null, pen, rectangle, 4, 4); return; }
        double perimeter = 2 * (rectangle.Width + rectangle.Height);
        double start = (double)GetValue(PhaseProperty) * perimeter;
        Point At(double distance)
        {
            distance %= perimeter;
            if (distance < rectangle.Width) return new(rectangle.Left + distance, rectangle.Top);
            distance -= rectangle.Width;
            if (distance < rectangle.Height) return new(rectangle.Right, rectangle.Top + distance);
            distance -= rectangle.Height;
            if (distance < rectangle.Width) return new(rectangle.Right - distance, rectangle.Bottom);
            return new(rectangle.Left, rectangle.Bottom - (distance - rectangle.Width));
        }
        for (int i = 0; i < 24; i++) dc.DrawLine(pen, At(start + i * 2), At(start + (i + 1) * 2));
    }
}
