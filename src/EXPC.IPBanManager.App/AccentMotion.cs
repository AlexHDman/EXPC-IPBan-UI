using System.Windows;

namespace EXPC.IPBanManager.App;

// Opt-in presentation only. Reduced Motion (or disabled system animations) leaves a static violet edge.
public static class AccentMotion
{
    public static readonly DependencyProperty IsEnabledProperty = DependencyProperty.RegisterAttached(
        "IsEnabled", typeof(bool), typeof(AccentMotion), new PropertyMetadata(false));
    public static bool GetIsEnabled(DependencyObject value) => (bool)value.GetValue(IsEnabledProperty);
    public static void SetIsEnabled(DependencyObject value, bool enabled) => value.SetValue(IsEnabledProperty, enabled);
}
