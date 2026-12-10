using EXPC.IPBanManager.Core;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;

namespace EXPC.IPBanManager.App;

public partial class MainWindow
{
    private async Task<object[]> VerifyOperationalLayoutAsync(Action<string, FrameworkElement, double> capture)
    {
        if (!smoke || !renderingFixtures) throw new InvalidOperationException("Synthetic operational verification only.");
        var checks = new List<object>(); var originalDpi = VisualTreeHelper.GetDpi(this);
        var savedLogs = Logs.ToArray();
        try
        {
            Logs.Clear();
            for (int i = 0; i < 80; i++) Logs.Add(new("12:30:00", i % 3 == 0 ? "PASS" : "INFO", "Synthetic operation event " + i));
            foreach (string language in new[] { "ru", "en" })
            foreach (double scale in new[] { 1d, 1.25, 1.5, 2d })
            foreach (var desktop in new[] { (1920d, 1080d, "1920x1080"), (2560d, 1440d, "2560x1440"), (1100d, 800d, "narrow"), (960d, 540d, "minimum") })
            {
                preferences = new(language, true); ApplyPreferences(); WindowState = WindowState.Normal;
                Width = desktop.Item3 is "narrow" or "minimum" ? desktop.Item1 : desktop.Item1 / scale;
                Height = desktop.Item3 is "narrow" or "minimum" ? desktop.Item2 : desktop.Item2 / scale;
                VisualTreeHelper.SetRootDpi(this, new DpiScale(scale, scale)); snapshot = HealthyFixture();
                actions.Report(UiActionPhase.Idle, "", "", "home");
                foreach (string target in PageMap.Pages)
                {
                    Navigate(target); UpdateHeader(); RenderPage(); UpdateLayout(); await Idle();
                    CheckPlacement(target);
                    if (SideLog)
                    {
                        if (LogSurface.ActualHeight < 300 || LogSurface.ActualHeight <= PageHost.ActualHeight - 10 || OperationLog.ActualHeight < 240)
                            throw new InvalidOperationException("Side log did not use the available vertical height.");
                        if (PageHost.ActualWidth / WorkspaceScroll.ActualWidth is < .62 or > .66)
                            throw new InvalidOperationException("Operational workspace/log balance outside target range.");
                    }
                    var scroll = Descendants<ScrollViewer>(OperationLog).First(); scroll.ScrollToEnd(); UpdateLayout(); await Idle();
                    if (scroll.ScrollableHeight <= 0 || Math.Abs(scroll.VerticalOffset - scroll.ScrollableHeight) > 2)
                        throw new InvalidOperationException("Operation log is not scrollable.");
                    scroll.ScrollToHome();
                    var entry = new LogEntry("12:31:00", "WARNING", "Synthetic long operation message " + string.Join(" ", Enumerable.Repeat("release-stage", 90)));
                    Logs.Add(entry); UpdateLayout(); OperationLog.ScrollIntoView(entry); await Idle();
                    if (!OperationLog.Items.Contains(entry) || scroll.ScrollableWidth > 1)
                        throw new InvalidOperationException("Live ObservableCollection update or long-message containment failed.");
                    if (!Equals(OperationLog.Columns[2].OnCopyingCellClipboardContent(entry), entry.Message))
                        throw new InvalidOperationException("Operation log message clipboard binding lost content.");
                    Logs.Remove(entry); scroll.ScrollToHome();
                    if (language == "ru" && scale == 1 && desktop.Item3 is "1920x1080" or "narrow" && target is "install" or "whitelist" or "protection")
                        capture("operational-" + desktop.Item3 + "-" + target, this, scale);
                    checks.Add(new { Check = "Shared operational placement, full-height/scrolling single log and live binding", language, scale, Desktop = desktop.Item3, target, Side = SideLog });
                }
                Navigate("recent"); RenderPage(); UpdateLayout(); await Idle();
                var tabs = Descendants<TabControl>(PageHost).Single(x => x.Name == "BlockSections");
                if (tabs.SelectedIndex != 1 || SideLog || Math.Abs(PageHost.ActualWidth - WorkspaceScroll.ActualWidth) > 1)
                    throw new InvalidOperationException("Recent history must remain selected and full width.");
                tabs.SelectedIndex = 0; UpdateLayout(); await Idle(); CheckPlacement("blocked");
                checks.Add(new { Check = "Recent history wide; switching back restores operational layout immediately", language, scale, Desktop = desktop.Item3 });
            }
            foreach (double width in new[] { 1349d, 1350d, 1366d, 1400d })
            {
                VisualTreeHelper.SetRootDpi(this, new DpiScale(1, 1)); WindowState = WindowState.Normal;
                Width = width; Height = 900; Navigate("home"); RenderPage(); UpdateLayout(); await Idle();
                var pair = Descendants<Grid>(PageHost).Single(x => x.Name == "DashboardPair");
                if ((pair.ColumnDefinitions.Count == 2) != (ActualWidth >= 1350))
                    throw new InvalidOperationException("Part 1 Home card threshold changed.");
                checks.Add(new { Check = "Home retains its original 1350 DIP card threshold", width });
            }
            foreach (string language in new[] { "ru", "en" })
            foreach (double scale in new[] { 1d, 1.25, 1.5, 2d })
            {
                preferences = new(language, true); ApplyPreferences(); VisualTreeHelper.SetRootDpi(this, new DpiScale(scale, scale));
                WindowState = WindowState.Maximized;
                foreach (string target in PageMap.Pages.Where(x => x != "home"))
                { Navigate(target); RenderPage(); UpdateLayout(); await Idle(); CheckPlacement(target); checks.Add(new { Check = "Maximized operational placement", language, scale, target }); }
                WindowState = WindowState.Normal; Width = 1920 / scale; Height = 1080 / scale;
                foreach (var reboot in new[] { new PendingRebootEvidence(), new(false, false, 9), new(true), new(false, true), new(true, true, 9), new(false, false, 1, true) })
                {
                    snapshot = new Snapshot { Reboot = reboot }; actions.Report(UiActionPhase.Idle, "", "", "install");
                    Navigate("install"); UpdateHeader(); RenderPage(); UpdateLayout(); await Idle();
                    var install = Descendants<Button>(PageHost).Single(x => x.Tag as string == "do-install");
                    bool enabled = !reboot.BlocksIPBanFileMutation;
                    if (install.IsEnabled != enabled) throw new InvalidOperationException("Install availability does not match reboot evidence.");
                    var notice = Descendants<StackPanel>(PageHost).SingleOrDefault(x => x.Name == "InstallUnavailableNotice");
                    if (!enabled && (notice == null || !Descendants<TextBlock>(notice).Any(x => x.Text == L.Get("InstallNextReboot")) ||
                        !Descendants<Button>(notice).Any(x => x.Tag as string == "refresh")))
                        throw new InvalidOperationException("Disabled Install is missing reason, next action or Check again.");
                    var steps = Descendants<System.Windows.Controls.Primitives.UniformGrid>(PageHost).Single(x => x.Name == "InstallationStages");
                    if (Descendants<TextBlock>(steps).Any(x => x.Text == L.Get("InstallStage.Pass")))
                        throw new InvalidOperationException("Absent IPBan cannot imply installation PASS.");
                    if (language == "ru" && scale == 1) capture("install-reboot-" + reboot.Classification + (reboot.AffectsIPBan ? "-ipban" : ""), this, scale);
                    checks.Add(new { Check = "Install reboot explanation and truthful absent-install stages", language, scale, reboot.Classification, enabled });
                }
            }
        }
        finally
        {
            WindowState = WindowState.Normal; VisualTreeHelper.SetRootDpi(this, originalDpi);
            Logs.Clear(); foreach (var entry in savedLogs) Logs.Add(entry);
            snapshot = HealthyFixture(); preferences = new("ru", true); ApplyPreferences(); Navigate("home"); UpdateHeader(); RenderPage();
        }
        return checks.ToArray();
        async Task Idle() => await Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
        void CheckPlacement(string target)
        {
            CheckFixedLayout();
            if (Descendants<DataGrid>(this).Count(x => x.Name == "OperationLog") != 1 ||
                !EmbeddedFullLog.IsVisible || !EmbeddedLogFolder.IsVisible || OperationLog.ClipboardCopyMode == DataGridClipboardCopyMode.None)
                throw new InvalidOperationException("Embedded log duplicated or existing actions/copy missing.");
            bool side = OperationalLayout.UseSideLog(target, showBlockHistory, WorkspaceWidth);
            if (Grid.GetColumn(LogSurface) != (side ? 1 : 0) || Grid.GetRow(LogSurface) != (side ? 0 : 2))
                throw new InvalidOperationException("Operational layout placement mismatch.");
        }
    }
}
