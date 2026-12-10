using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace EXPC.IPBanManager.App;

// One presentation component for both nearby results and the fixed operation area.
public sealed class ActionStatusView : StackPanel
{
    public bool Compact { get; set; }
    public static bool ReducedMotion { get; set; }
    private readonly TextBlock title = new() { FontSize = 16, TextTrimming = TextTrimming.CharacterEllipsis };
    private readonly TextBlock message = new() { FontSize = 13, TextTrimming = TextTrimming.CharacterEllipsis, Margin = new(0, 2, 0, 0) };
    private readonly ProgressBar progress = new() { IsIndeterminate = true, Height = 2, Margin = new(0, 4, 0, 0) };
    public ActionStatusView() { Children.Add(title); Children.Add(message); Children.Add(progress); Show(ActionStatus.Idle); }
    public void Show(ActionStatus status, string? accent = null)
    {
        title.Text = status.Symbol + "  " + L.Display(status.Title);
        title.Visibility = Compact ? Visibility.Collapsed : Visibility.Visible;
        title.Foreground = new SolidColorBrush((Color)ColorConverter.ConvertFromString(accent ?? status.Color));
        progress.Foreground = title.Foreground;
        message.Text = Compact ? L.Display(status.Message).Replace("\r", " ").Replace("\n", " ") : L.Display(status.Message);
        message.TextWrapping = Compact ? TextWrapping.NoWrap : TextWrapping.Wrap;
        message.Foreground = Compact ? title.Foreground : new SolidColorBrush((Color)ColorConverter.ConvertFromString("#92ADB7"));
        progress.IsIndeterminate = status.IsWorking && !ReducedMotion;
        progress.Value = ReducedMotion ? 100 : 0;
        progress.Visibility = status.IsWorking ? Visibility.Visible : Visibility.Collapsed;
        ToolTip = status.Title + "\n" + status.Message;
    }
}
