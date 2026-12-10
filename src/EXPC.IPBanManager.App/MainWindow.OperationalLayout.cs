using System.Windows;
using System.Windows.Controls;

namespace EXPC.IPBanManager.App;

public partial class MainWindow
{
    private bool showBlockHistory;
    private double WorkspaceWidth => Math.Max(0, ActualWidth - LayoutRoot.ColumnDefinitions[0].Width.Value - 26);
    private bool SideLog => OperationalLayout.UseSideLog(page, showBlockHistory, WorkspaceWidth);
    private double FunctionalWidth => SideLog ? (WorkspaceWidth - 12) * .64 : WorkspaceWidth;

    private void UpdateOperationalLayout()
    {
        if (WorkspaceScroll == null) return;
        bool side = SideLog;
        bool showOperation = !startup.CanUseState || actions.ShowOperationStrip;
        OperationSurface.Visibility = showOperation ? Visibility.Visible : Visibility.Collapsed;
        WorkspaceScroll.ColumnDefinitions[0].Width = new GridLength(side ? 64 : 1, GridUnitType.Star);
        WorkspaceScroll.ColumnDefinitions[1].Width = side ? new GridLength(36, GridUnitType.Star) : new GridLength(0);
        WorkspaceScroll.RowDefinitions[1].Height = new GridLength(showOperation ? 60 : 0);
        WorkspaceScroll.RowDefinitions[2].Height = new GridLength(side ? 0 : Math.Max(64, (ActualHeight < 760 ? 90 : 142) - (showOperation ? 60 : 0)));
        Grid.SetColumn(LogSurface, side ? 1 : 0); Grid.SetRow(LogSurface, side ? 0 : 2); Grid.SetRowSpan(LogSurface, side ? 2 : 1);
        LogSurface.Margin = side ? new Thickness(12, 0, 0, 0) : new Thickness(0);
        OperationLog.Tag = side ? "SideLog" : "BottomLog";
        OperationLog.RowHeight = side ? double.NaN : 24;
    }
}
