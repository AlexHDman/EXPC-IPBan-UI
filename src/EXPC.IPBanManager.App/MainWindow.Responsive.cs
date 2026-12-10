using System.Windows;
using System.Windows.Shell;

namespace EXPC.IPBanManager.App;

public partial class MainWindow
{
    private void UpdateResponsiveLayout()
    {
        if (ProductTitle == null) return;
        bool compact = ActualWidth > 0 && ActualWidth < 1650;
        bool shortWindow = ActualHeight < 760;
        ProductTitle.FontSize = compact ? 36 : ActualWidth >= 1850 ? 46 : 39;
        HeaderLogo.Width = compact ? 96 : 144; HeaderLogo.Height = HeaderLogo.Width;
        HeaderTagline.FontSize = compact ? 17 : 19;
        HeaderGrid.ColumnDefinitions[1].Width = new GridLength(compact ? 0 : 588);
        HeaderGrid.RowDefinitions[1].Height = new GridLength(compact ? 90 : 0);
        System.Windows.Controls.Grid.SetRow(HeaderStatusPair, compact ? 1 : 0);
        System.Windows.Controls.Grid.SetColumn(HeaderStatusPair, compact ? 0 : 1);
        System.Windows.Controls.Grid.SetColumnSpan(HeaderStatusPair, compact ? 3 : 1);
        HeaderStatusPair.Width = compact ? 648 : double.NaN;
        HeaderStatusPair.Height = compact ? 82 : 112;
        HeaderStatusPair.HorizontalAlignment = compact ? HorizontalAlignment.Right : HorizontalAlignment.Stretch;
        LayoutRoot.RowDefinitions[0].Height = new GridLength(compact ? 202 : 162);
        LayoutRoot.ColumnDefinitions[0].Width = new GridLength(ActualWidth < 1200 ? 220 : 274);
        SidebarLogo.Width = shortWindow ? 260 : 360; SidebarLogo.Height = SidebarLogo.Width * 775 / 2030;
        FooterBrandColumn.Width = new GridLength(SidebarLogo.Width + 18);
        LayoutRoot.RowDefinitions[4].Height = new GridLength(shortWindow ? 122 : 160);
        WindowChrome.GetWindowChrome(this).CaptionHeight = LayoutRoot.RowDefinitions[0].Height.Value + 5;
        UpdateOperationalLayout();
    }
}
