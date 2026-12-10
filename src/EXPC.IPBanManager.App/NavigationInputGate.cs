using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace EXPC.IPBanManager.App;

public static class NavigationInputGate
{
    // IsEnabled is deliberately untouched: busy is an input policy, not a theme state.
    public static void Apply(ListBox navigation, bool blocked)
    {
        if (blocked)
        {
            navigation.IsHitTestVisible = false;
            navigation.Focusable = false;
            KeyboardNavigation.SetTabNavigation(navigation, KeyboardNavigationMode.None);
            KeyboardNavigation.SetControlTabNavigation(navigation, KeyboardNavigationMode.None);
            KeyboardNavigation.SetDirectionalNavigation(navigation, KeyboardNavigationMode.None);
        }
        else
        {
            navigation.ClearValue(UIElement.IsHitTestVisibleProperty);
            navigation.ClearValue(UIElement.FocusableProperty);
            navigation.ClearValue(KeyboardNavigation.TabNavigationProperty);
            navigation.ClearValue(KeyboardNavigation.ControlTabNavigationProperty);
            navigation.ClearValue(KeyboardNavigation.DirectionalNavigationProperty);
        }
    }
}
