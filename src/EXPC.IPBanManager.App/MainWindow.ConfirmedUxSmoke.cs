using EXPC.IPBanManager.Core;
using EXPC.IPBanManager.Infrastructure.Windows;
using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;

namespace EXPC.IPBanManager.App;

public partial class MainWindow
{
    private async Task<object[]> VerifyConfirmedUxAsync(Action<string, FrameworkElement, double> capture)
    {
        var checks = new List<object>();
        var originalDpi = VisualTreeHelper.GetDpi(this);
        var healthy = HealthyFixture();
        try
        {
            snapshot = healthy; preset = ["198.51.100.200"]; presetError = "";
            snapshot = snapshot with { Whitelist = preset };
            foreach (string language in new[] { "ru", "en" })
            foreach (double dpi in new[] { 1d, 1.25, 1.5, 2d })
            foreach (bool minimum in new[] { false, true })
            {
                preferences = new(language, true); ApplyPreferences(); DecorateNavigation();
                actions.Report(UiActionPhase.Idle, "", "", page);
                Width = minimum ? MinWidth : 1440; Height = minimum ? MinHeight : 940;
                VisualTreeHelper.SetRootDpi(this, new DpiScale(dpi, dpi));
                foreach (string target in new[] { "whitelist", "blocked" })
                {
                    Navigate(target); UpdateHeader(); RenderPage(); input!.Text = "198.51.100.200";
                    UpdateLayout(); await Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
                    var host = (ScrollViewer)input.Template.FindName("PART_ContentHost", input);
                    var start = input.GetRectFromCharacterIndex(0);
                    var end = input.GetRectFromCharacterIndex(input.Text.Length - 1, true);
                    var viewport = host.TransformToAncestor(input).TransformBounds(new Rect(host.RenderSize));
                    if (start.IsEmpty || end.IsEmpty || start.X < viewport.Left - 1 || end.Right > viewport.Right + 1 ||
                        start.Y < viewport.Top - 1 || end.Bottom > viewport.Bottom + 1 || host.ScrollableWidth > 0)
                        throw new InvalidOperationException($"IPv4 input clipping: {language}/{dpi}/{minimum}/{target}; chars={start}/{end}; viewport={viewport}");
                    // Also reserve enough width for the longest dotted-quad, not only our RFC5737 fixture.
                    var longest = new TextBlock { Text = string.Join('.', Enumerable.Repeat("255", 4)), FontFamily = input.FontFamily, FontSize = input.FontSize };
                    longest.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
                    if (longest.DesiredSize.Width + 4 > viewport.Width) throw new InvalidOperationException("IPv4 input too narrow.");
                    if (target == "whitelist")
                    {
                        var address = Descendants<TextBlock>(table!).First(x => x.Text == "198.51.100.200");
                        var natural = new TextBlock { Text = address.Text, FontFamily = address.FontFamily, FontSize = address.FontSize };
                        natural.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
                        if (natural.DesiredSize.Width > address.ActualWidth + 1 || natural.DesiredSize.Height > address.ActualHeight + 1)
                            throw new InvalidOperationException("IPv4 table clipping.");
                        capture($"ux-ipv4-{language}-{dpi}-{minimum}", this, dpi);
                        if (language == "ru" && !minimum && dpi <= 1.5)
                            checks.AddRange(await VerifyTrustedButtonAccentsAsync(dpi, capture));
                    }
                    checks.Add(new { Check = "IPv4 input/table visibility", language, dpi, minimum, target });
                }
            }
            Width = 1440; Height = 940; VisualTreeHelper.SetRootDpi(this, originalDpi);
            preferences = new("ru", true); ApplyPreferences(); DecorateNavigation();
            snapshot = healthy; preset = ["192.0.2.10"]; Navigate("whitelist"); UpdateHeader(); RenderPage();
            actions.Report(UiActionPhase.Idle, "", "", page); UpdateActionViews(); UpdateLayout();
            double expanded = LogSurface.ActualHeight;
            if (OperationSurface.IsVisible || WorkspaceScroll.RowDefinitions[1].ActualHeight != 0) throw new InvalidOperationException("Idle operation strip retained space.");
            actions.TryBegin(new(page, "fixture", "Synthetic operation")); actions.Progress(L.Get("TrustedLoading")); UpdateActionViews(); UpdateLayout();
            if (!OperationSurface.IsVisible || LogSurface.ActualHeight >= expanded) throw new InvalidOperationException("Live operation/log sizing failed.");
            capture("ux-active-operation", this, 1);
            actions.Complete(UiActionPhase.Success, "Synthetic completed"); UpdateActionViews(); UpdateLayout();
            if (OperationSurface.IsVisible || Math.Abs(LogSurface.ActualHeight - expanded) > 1) throw new InvalidOperationException("Completed operation did not release space.");
            checks.Add(new { Check = "Idle/active/completed strip and log expansion", ExpandedHeight = expanded, ExtraPixels = 60 });

            operationFrameProbe = async () =>
            {
                UpdateLayout();
                if (!OperationSurface.IsVisible || actions.Pending != null) throw new InvalidOperationException("Routine action did not directly enter working state.");
                await Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
            };
            foreach (var item in new[] { ("install", "do-install"), ("profile", "do-profile"), ("service", "do-service"),
                ("service", "do-restart"), ("whitelist", "apply-preset"), ("blocked", "do-unban"), ("blocked", "unban-selected") })
            {
                snapshot = item.Item2 == "do-install" ? new() : healthy;
                if (item.Item2 == "apply-preset") trustedApply.Imported(true); // Pending synthetic personal-list change.
                Navigate(item.Item1); RenderPage(); if (input != null) input.Text = "203.0.113.40";
                if (item.Item2 == "unban-selected") table!.SelectedIndex = 0;
                ClickAction(item.Item2); await WaitActionAsync();
                if (actions.Pending != null || actions.Current.Action != item.Item2 || actions.Current.Phase != UiActionPhase.Warning)
                    throw new InvalidOperationException("Routine action/readonly guard failed: " + item.Item2);
                checks.Add(new { Check = "Direct routine action, backend blocked by readonly guard", Action = item.Item2 });
            }
            operationFrameProbe = null;
            snapshot = healthy; Navigate("recovery");
            foreach (string action in new[] { "force", "do-remove" })
            {
                RenderPage(); ClickAction(action); UpdateLayout();
                if (actions.Pending is not { Danger: true } || !Descendants<Button>(PageHost).Any(x => x.Tag as string == "refresh") ||
                    !Descendants<Button>(PageHost).Any(x => x.Tag as string == "force")) throw new InvalidOperationException("Destructive confirmation replaced the actual page.");
                capture("ux-inline-" + action, this, 1);
                var token = actions.Pending.Token; actions.CancelConfirmation(); RenderPage();
                if (actions.TryConfirm(token, page, out _)) throw new InvalidOperationException("Cancelled destructive action executed.");
                checks.Add(new { Check = "Destructive inline confirmation/cancel with original controls", Action = action });
            }
            Navigate("whitelist"); RenderPage();
            string importPath = Path.Combine(App.VerificationDirectory, "trusted-input.txt"), exportPath = Path.Combine(App.VerificationDirectory, "trusted-output.txt");
            await File.WriteAllTextAsync(importPath, "192.0.2.10;198.51.100.200\n198.51.100.200,192.0.2.999\n", new UTF8Encoding(false));
            presetStore.Merge(["192.0.2.10"]);
            var configWhitelist = snapshot.Whitelist.ToArray();
            trustedFilePicker = import => import ? importPath : exportPath;
            ClickAction("import-preset"); await WaitActionAsync();
            if (actions.Current.Phase != UiActionPhase.Warning || !preset.Contains("198.51.100.200") || !snapshot.Whitelist.SequenceEqual(configWhitelist) || targetIndex != 0)
                throw new InvalidOperationException("Import did not update only the personal preset.");
            if (!File.ReadAllText(manager.ApplicationLog.FilePath).Contains("192.0.2.999", StringComparison.Ordinal)) throw new InvalidOperationException("Invalid TXT entry missing in operation log.");
            capture("ux-import-result", this, 1);
            Width = MinWidth; Height = MinHeight; UpdateLayout();
            await Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle); UpdateLayout();
            capture("ux-import-result-minimum", this, 1);
            // Compact desktops deliberately scroll the page. Verify the input and complete
            // address row can be reached, rather than requiring the entire table above the fold.
            var pageScroll = Descendants<ScrollViewer>(PageHost).First();
            foreach (var control in new FrameworkElement[] { input!, Descendants<TextBlock>(table!).First(x => x.Text == "198.51.100.200") })
            {
                control.BringIntoView(); UpdateLayout();
                await Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
                var bounds = control.TransformToAncestor(pageScroll).TransformBounds(new Rect(control.RenderSize));
                if (bounds.Top < -1 || bounds.Bottom > pageScroll.ViewportHeight + 1 || bounds.Left < -1 || bounds.Right > pageScroll.ViewportWidth + 1)
                    throw new InvalidOperationException($"Import result cannot reveal complete IPv4 control: {control.GetType().Name}; bounds={bounds}; viewport={pageScroll.ViewportWidth}/{pageScroll.ViewportHeight}");
            }
            pageScroll.ScrollToEnd(); UpdateLayout();
            if (Math.Abs(pageScroll.VerticalOffset - pageScroll.ScrollableHeight) > 1) throw new InvalidOperationException("Compact page cannot reach its last row.");
            checks.Add(new { Check = "Compact imported IPv4 input and full address row reachable through page scroll" });
            capture("ux-import-result-minimum", this, 1); Width = 1440; Height = 940;
            ClickAction("export-preset"); await WaitActionAsync();
            if (actions.Current.Phase != UiActionPhase.Success || !TrustedTextFile.Read(exportPath).Addresses.SequenceEqual(preset))
                throw new InvalidOperationException("Export round trip failed.");
            trustedFilePicker = _ => null;
            string hash = BackupService.Hash(presetStore.FilePath);
            ClickAction("import-preset"); await WaitActionAsync();
            if (hash != BackupService.Hash(presetStore.FilePath)) throw new InvalidOperationException("Dialog cancel changed the preset.");
            checks.Add(new { Check = "Actual import/export/cancel handlers; synthetic picker paths; no config mutation" });
            checks.Add(new { Check = "Native Open/Save dialog interaction", Result = "NOT VERIFIED - injected paths only" });
            return checks.ToArray();
        }
        finally
        { trustedFilePicker = null; operationFrameProbe = null; VisualTreeHelper.SetRootDpi(this, originalDpi); snapshot = healthy; }

        async Task WaitActionAsync()
        {
            var watch = System.Diagnostics.Stopwatch.StartNew();
            while (executing && watch.Elapsed < TimeSpan.FromSeconds(10))
            { await Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle); await Task.Delay(15); }
            if (executing) throw new TimeoutException("Synthetic action timed out.");
            UpdateLayout();
        }
    }
}
