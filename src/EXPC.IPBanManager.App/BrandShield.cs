using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;

namespace EXPC.IPBanManager.App;

// Vector control: no generated bitmap or private runtime data in branding.
public sealed class BrandShield : Viewbox
{
    public BrandShield()
    {
        var canvas = new Canvas { Width = 48, Height = 56 };
        canvas.Children.Add(new Path { Data = Geometry.Parse("M24,3 L44,10 L42,29 Q40,41 24,51 Q8,41 6,29 L4,10 Z"), Stroke = new SolidColorBrush(Color.FromRgb(37, 213, 219)), StrokeThickness = 2.5, Fill = new SolidColorBrush(Color.FromRgb(9, 47, 57)) });
        canvas.Children.Add(new Path { Data = Geometry.Parse("M14,26 L21,33 L34,19"), Stroke = new SolidColorBrush(Color.FromRgb(57, 231, 140)), StrokeThickness = 3, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round });
        Child = canvas;
    }
}
