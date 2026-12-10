using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Threading;

namespace EXPC.IPBanManager.App;

public partial class MainWindow
{
    // Synthetic state-property injection into our own readonly WPF fixture. No input is sent
    // to Windows and no action is clicked; this exercises actual template trigger precedence.
    private async Task<object[]> VerifyTrustedButtonAccentsAsync(double dpi, Action<string, FrameworkElement, double> capture)
    {
        if (!smoke || !renderingFixtures) throw new InvalidOperationException("Accent verification requires readonly fixtures.");
        var buttons = new[] { "import-preset", "export-preset" }
            .Select(tag => Descendants<Button>(PageHost).Single(x => x.Tag as string == tag)).ToArray();
        var sizes = buttons.Select(x => x.RenderSize).ToArray();
        var mouseKey = (DependencyPropertyKey)typeof(UIElement).GetField("IsMouseOverPropertyKey", BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public)!.GetValue(null)!;
        var pressed = typeof(ButtonBase).GetProperty(nameof(ButtonBase.IsPressed))!;
        var checks = new List<object>();
        try
        {
            foreach (string state in new[] { "normal", "hover", "pressed", "disabled" })
            {
                foreach (var button in buttons)
                {
                    button.IsEnabled = true;
                    button.SetValue(mouseKey, state != "normal");
                    pressed.SetValue(button, state is "pressed" or "disabled");
                    button.IsEnabled = state != "disabled";
                }
                UpdateLayout(); await Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
                for (int i = 0; i < buttons.Length; i++)
                {
                    var button = buttons[i];
                    var frame = (Border)button.Template.FindName("Frame", button);
                    var color = ((SolidColorBrush)frame.Background).Color;
                    if (color.A is 0 or > 72 || (i == 0 ? color.G <= color.R || color.G <= color.B : color.R <= color.G || color.G <= color.B))
                        throw new InvalidOperationException("TXT accent palette or translucency incorrect: " + state);
                    if (button.RenderSize != sizes[i] || frame.CornerRadius != new CornerRadius(6))
                        throw new InvalidOperationException("TXT accent changed geometry: " + state);
                    foreach (var text in Descendants<TextBlock>(button))
                    {
                        var natural = new TextBlock { Text = text.Text, FontSize = text.FontSize, FontFamily = text.FontFamily };
                        natural.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
                        if (natural.DesiredSize.Width > text.ActualWidth + 1 || natural.DesiredSize.Height > text.ActualHeight + 1)
                            throw new InvalidOperationException("TXT button caption clipped: " + state);
                    }
                }
                capture($"trusted-buttons-{dpi}-{state}", this, dpi);
                checks.Add(new { Check = "Scoped TXT accents; actual template states and no clipping", dpi, state, Method = "Synthetic WPF state properties, not physical pointer input" });
            }
        }
        finally
        {
            foreach (var button in buttons) { pressed.SetValue(button, false); button.SetValue(mouseKey, false); button.IsEnabled = true; }
            UpdateLayout();
        }
        return checks.ToArray();
    }
}
