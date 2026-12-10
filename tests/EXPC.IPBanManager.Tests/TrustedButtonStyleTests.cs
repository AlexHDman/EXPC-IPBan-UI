using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using Xunit;

namespace EXPC.IPBanManager.Tests;

public class TrustedButtonStyleTests
{
    [Theory]
    [InlineData("TrustedImportButton", "#2439C88B", "#3639C88B", "#4639C88B", "#1239C88B")]
    [InlineData("TrustedExportButton", "#22D9B86C", "#32D9B86C", "#42D9B86C", "#10D9B86C")]
    public void ActualTemplateStatesKeepTranslucentAccentAndGeometry(string key, string normal, string hover, string pressed, string disabled)
        => ThemeRegressionTests.Sta(() =>
        {
            var resources = ThemeRegressionTests.Theme();
            var button = new Button { Content = "TXT", Style = (Style)resources[key] };
            button.Resources.MergedDictionaries.Add(resources);
            button.ApplyTemplate(); button.Measure(new Size(180, 60)); button.Arrange(new Rect(0, 0, 180, 60)); button.UpdateLayout();
            var frame = (Border)button.Template.FindName("Frame", button);
            var ordinary = new Button { Style = (Style)resources[typeof(Button)] };
            Assert.Equal(ordinary.Padding, button.Padding); Assert.Equal(ordinary.Margin, button.Margin);
            Assert.Equal(ordinary.FontSize, button.FontSize); Assert.Equal(new CornerRadius(6), frame.CornerRadius);
            var mouseKey = (DependencyPropertyKey)typeof(UIElement).GetField("IsMouseOverPropertyKey", BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public)!.GetValue(null)!;
            var press = typeof(ButtonBase).GetProperty(nameof(ButtonBase.IsPressed))!;
            Check(normal);
            button.SetValue(mouseKey, true); Check(hover);
            press.SetValue(button, true); Check(pressed);
            button.IsEnabled = false; Check(disabled);
            press.SetValue(button, false); button.SetValue(mouseKey, false); button.IsEnabled = true; Check(normal);
            void Check(string expected)
            {
                button.UpdateLayout();
                var color = Assert.IsType<SolidColorBrush>(frame.Background).Color;
                Assert.Equal((Color)ColorConverter.ConvertFromString(expected), color);
                Assert.InRange(color.A, (byte)1, (byte)72);
                Assert.Equal(button.IsEnabled ? 1 : .58, frame.Opacity);
                Assert.Equal(180, button.ActualWidth + button.Margin.Left + button.Margin.Right);
                Assert.Equal(60, button.ActualHeight + button.Margin.Top + button.Margin.Bottom);
                var foreground = Assert.IsType<SolidColorBrush>(button.Foreground).Color;
                double a = color.A / 255d;
                double background = Luminance(a * color.R + (1 - a) * 12, a * color.G + (1 - a) * 36, a * color.B + (1 - a) * 44);
                double contrast = (Luminance(foreground.R, foreground.G, foreground.B) + .05) / (background + .05);
                Assert.True(contrast >= 4.5, $"Text contrast {contrast:F2} in {key}/{expected}");
            }
        });
    private static double Luminance(double r, double g, double b)
    {
        static double Linear(double channel) { double s = channel / 255; return s <= .04045 ? s / 12.92 : Math.Pow((s + .055) / 1.055, 2.4); }
        return .2126 * Linear(r) + .7152 * Linear(g) + .0722 * Linear(b);
    }
    [Fact] public void OrdinaryButtonsKeepTheirOriginalUnaccentedTemplate() => ThemeRegressionTests.Sta(() =>
    {
        var resources = ThemeRegressionTests.Theme();
        var ordinary = new Button { Style = (Style)resources[typeof(Button)] };
        ordinary.Resources.MergedDictionaries.Add(resources);
        Assert.IsType<LinearGradientBrush>(ordinary.Background);
        var accent = new Button { Style = (Style)resources["TrustedImportButton"] };
        Assert.NotSame(ordinary.Template, accent.Template);
    });
}
