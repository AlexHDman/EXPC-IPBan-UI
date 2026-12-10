using System.IO;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace EXPC.IPBanManager.App;

public partial class MainWindow
{
    private async Task RunPhase04SmokeAsync()
    {
        string directory = Path.Combine(App.VerificationDirectory, "phase04"); Directory.CreateDirectory(directory);
        var checks = new List<object>();
        var failures = new HashSet<string>();
        var originalDpi = VisualTreeHelper.GetDpi(this);
        try
        {
            if (WindowState != WindowState.Maximized) throw new InvalidOperationException("Default startup must be Maximized.");
            checks.Add(new { Check = "Default Maximized startup before fixtures" });
            WindowState = WindowState.Normal;
            renderingFixtures = true; drafts.Clear(); input = null; table = null;
            snapshot = HealthyFixture() with
            {
                Whitelist = ["192.0.2.10", "198.51.100.20", "203.0.113.30", "192.0.2.40"],
                Recent = Enumerable.Range(1, 12).Select(i => new Core.BanRecord("2026-10-04 12:30:00", "203.0.113." + (40 + i), "6", "24:00:00", "BANNED")).ToArray()
            };
            snapshot = snapshot with { Firewall = snapshot.Firewall with { Whitelist = snapshot.Whitelist } };
            preset = snapshot.Whitelist; presetError = "";
            available = new("4.2.0", DateTimeOffset.UtcNow);
            foreach (string language in new[] { "ru", "en" })
            {
                preferences = new(language, true); ApplyPreferences(); DecorateNavigation();
                actions.Report(UiActionPhase.Info, L.Get("UI058"), "RFC 5737 synthetic fixture", "home");
                Logs.Clear(); Logs.Add(new("12:30:00", "INFO", "RFC 5737 synthetic fixture"));
                for (int i = 1; i <= 3; i++) Logs.Add(new("12:30:0" + i, "PASS", L.Get("UI156")));
                foreach (double dpi in new[] { 1d, 1.25, 1.5, 2d })
                foreach (var desktop in new[] { (1920d, 1080d, "1920x1080"), (2560d, 1440d, "2560x1440"), (0d, 0d, "minimum") })
                {
                    bool minimum = desktop.Item3 == "minimum";
                    Width = minimum ? MinWidth : desktop.Item1 / dpi; Height = minimum ? MinHeight : desktop.Item2 / dpi;
                    VisualTreeHelper.SetRootDpi(this, new DpiScale(dpi, dpi));
                    foreach (string target in Core.PageMap.Pages)
                    {
                        Navigate(target); UpdateHeader(); RenderPage(); UpdateLayout();
                        await Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
                        string stage = $"{language}/{dpi}/{desktop.Item3}/{target}";
                        CheckFixedLayout(); AssertNoRawBooleans();
                        CheckHeaderLayout(stage);
                        if (target == "maintenance")
                        {
                            var selector=Descendants<ComboBox>(PageHost).Single(x=>x.Name=="VersionChannelSelector");
                            var buttons=Descendants<Button>(PageHost).Where(x=>x.Name is "SwitchToFrontier" or "ReturnToStable").ToArray();
                            if(selector.Items.Count!=2 || buttons.Length!=2 || buttons.Any(x=>x.IsEnabled || string.IsNullOrWhiteSpace(x.ToolTip?.ToString())))
                                throw new InvalidOperationException("Version channel activation must stay disabled with explicit reasons.");
                            selector.SelectedIndex=1;
                            if(selectedDevelopmentChannel!=Core.VersionChannel.Frontier || buttons.Any(x=>x.IsEnabled))
                                throw new InvalidOperationException("Channel selection enabled unavailable Frontier.");
                            selector.SelectedIndex=0;
                            checks.Add(new {Check="Version channel selection / disabled reasons",language,dpi,Desktop=desktop.Item3});
                        }
                        if (PageHost.Children[0] is ScrollViewer homeScroll && homeScroll.ScrollableWidth > 1)
                            failures.Add(stage + ": unexpected horizontal Home scroll");
                        foreach (var error in ThemeRuntimeAudit.LightSurfaces(this)) failures.Add(stage + ": " + error);
                        foreach (TextBlock text in Descendants<TextBlock>(PageHost).Where(x => x.IsVisible))
                        {
                            if (language == "en" && Regex.IsMatch(text.Text, "[А-Яа-яЁё]") && text.Text != "Русский")
                                failures.Add(stage + ": untranslated text " + text.Text);
                            if (target is "protection" or "maintenance" or "system")
                            {
                                var bounds = text.TransformToAncestor(PageHost).TransformBounds(new Rect(text.RenderSize));
                                if (bounds.Right > PageHost.ActualWidth + 2) failures.Add(stage + ": clipped page text horizontally " + text.Text);
                            }
                        }
                        foreach (var element in Descendants<FrameworkElement>(PageHost).Where(x => x.IsVisible && x is Button or DataGrid))
                        {
                            if (ActualHeight < 1000 || target is "home" or "install" or "protection" or "maintenance" or "system") continue; // Compact and paired pages own vertical scrolling.
                            var bounds = element.TransformToAncestor(PageHost).TransformBounds(new Rect(element.RenderSize));
                            if (bounds.Bottom > PageHost.ActualHeight + 2 || bounds.Right > PageHost.ActualWidth + 2)
                                failures.Add(stage + ": workspace overflow " + element.GetType().Name);
                            if (element is Button button)
                                foreach (var label in Descendants<TextBlock>(button).Where(x => x.IsVisible))
                                {
                                    var labelBounds = label.TransformToAncestor(button).TransformBounds(new Rect(label.RenderSize));
                                    if (labelBounds.Top < -1 || labelBounds.Bottom > button.ActualHeight + 1)
                                        failures.Add(stage + ": clipped button text " + label.Text);
                                }
                        }
                        checks.Add(new { language, dpi, minimum, Desktop = desktop.Item3, target, Width = ActualWidth, Height = ActualHeight });
                        if (dpi == 1 || !minimum && target is "home" or "protection") Capture(stage.Replace('/', '-'), this, dpi);
                        if (target is "home" or "install" or "protection" or "maintenance" or "system")
                        {
                            var scroll = Descendants<ScrollViewer>(PageHost).First();
                            scroll.ScrollToEnd(); UpdateLayout();
                            await Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
                            if (scroll.ScrollableWidth > 1 || Math.Abs(scroll.VerticalOffset - scroll.ScrollableHeight) > 2)
                                failures.Add(stage + ": consolidated page cannot reach its end");
                            scroll.ScrollToHome(); UpdateLayout();
                        }
                    }
                }
            }
            var healthy = snapshot;
            VisualTreeHelper.SetRootDpi(this, new DpiScale(1, 1));
            foreach (string language in new[] { "ru", "en" })
            foreach (bool minimum in new[] { false, true })
            foreach (double stateDpi in new[] { 1d, 1.25, 1.5, 2d })
            foreach (var state in new[] { ("absent", new Core.Snapshot()), ("broken", healthy with { ConfigValid = false }),
                ("reboot", healthy with { PendingReboot = true }), ("stopped", healthy with { Service = healthy.Service with { State = "Stopped" } }) })
            {
                preferences = new(language, true); ApplyPreferences(); DecorateNavigation(); snapshot = state.Item2;
                Width = minimum ? MinWidth : 1440; Height = minimum ? MinHeight : 940;
                VisualTreeHelper.SetRootDpi(this, new DpiScale(stateDpi, stateDpi));
                string target = state.Item1 == "absent" ? "install" : state.Item1 == "stopped" ? "service" : "recovery";
                Navigate(target); UpdateHeader(); RenderPage(); UpdateLayout();
                await Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
                string stage = language + "-" + stateDpi + "-" + (minimum ? "minimum" : "default") + "-" + state.Item1;
                CheckHeaderLayout(stage);
                foreach (TextBlock label in Descendants<TextBlock>(PageHost).Where(x => x.IsVisible))
                {
                    var bounds = label.TransformToAncestor(PageHost).TransformBounds(new Rect(label.RenderSize));
                    if (bounds.Right > PageHost.ActualWidth + 2) failures.Add(stage + ": clipped state text horizontally " + label.Text);
                }
                Capture(stage, this, stateDpi); checks.Add(new { language, minimum, dpi = stateDpi, State = state.Item1, target });
            }
            foreach (string language in new[] { "ru", "en" })
            foreach (bool reducedMotion in new[] { false, true })
            {
                preferences = new(language, reducedMotion); ApplyPreferences();
                snapshot = healthy with { PolicyValid = false, PolicyMismatchKeys = ["BanTime"] }; UpdateHeader(); UpdateLayout();
                Attention_Click(this, new RoutedEventArgs()); UpdateLayout();
                if (page != "protection") throw new InvalidOperationException("Single issue did not route to Protection.");
                await Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle); UpdateLayout();
                var policySection = Descendants<FrameworkElement>(PageHost).Single(x => x.Tag as string == "section:policy");
                var sectionBounds = policySection.TransformToAncestor(PageHost).TransformBounds(new Rect(policySection.RenderSize));
                if (sectionBounds.Bottom < 1 || sectionBounds.Top >= PageHost.ActualHeight ||
                    !Descendants<TextBlock>(policySection).Any(x => x.Text.Contains("BanTime")))
                    throw new InvalidOperationException("Attention did not reveal policy section and exact mismatch reason.");
                var warning = Descendants<TextBlock>(Navigation).Single(x => x.Text == "!");
                if (warning.HasAnimatedProperties || warning.RenderTransform.HasAnimatedProperties)
                    throw new InvalidOperationException("Warning indicator should be static.");
                snapshot = snapshot with { PendingReboot = true }; UpdateHeader();
                Attention_Click(this, new RoutedEventArgs()); UpdateLayout();
                if (page != "home" || !Descendants<TextBlock>(PageHost).Any(x => x.Text.Contains(L.Get("issue.PROFILE_INACTIVE"))) ||
                    !Descendants<TextBlock>(PageHost).Any(x => x.Text.Contains(L.Get("issue.REBOOT_REQUIRED"))))
                    throw new InvalidOperationException("Multiple issue list missing.");
                snapshot = healthy; UpdateHeader(); RenderPage(); UpdateLayout();
                if (Descendants<TextBlock>(Navigation).Any(x => x.Text == "!"))
                    throw new InvalidOperationException("Corrected issue indicator did not clear.");
                checks.Add(new { Check = "Attention routing, inline reasons, immediate indicator clear", language, reducedMotion });
            }
            checks.AddRange(await VerifyConfirmedUxAsync(Capture));
            checks.AddRange(await VerifyTrustedApplyImportAsync());
            checks.AddRange(await VerifyRecoveryResultPresentationAsync(Capture));
            checks.AddRange(await VerifyVisualRefactorAsync(Capture));
            checks.AddRange(await VerifyFirewall064Async(Capture));
            checks.AddRange(await VerifyBrandingAsync(Capture));
            checks.AddRange(await VerifyGlobalCardAsync(Capture));
            checks.AddRange(await VerifyOperationalLayoutAsync(Capture));
            foreach (string language in new[] { "ru", "en" })
            {
                L.SetLanguage(language);
                var card = Core.ProtectionCardData.From(HealthyFixture(), "SYNTHETIC-SERVER", DateTimeOffset.Now);
                File.WriteAllBytes(Path.Combine(directory, "protection-card-" + language + ".png"), ProtectionCardRenderer.Png(card));
                checks.Add(new { Check = "PNG export from privacy-allowlisted aggregate DTO", language, Width = ProtectionCardRenderer.Width, Height = ProtectionCardRenderer.Height });
            }
            L.SetLanguage(preferences.Language);
            snapshot = healthy;
            Navigate("recovery"); RenderPage(); ClickAction("do-remove");
            if (actions.Pending is not { Danger: true } || actions.Pending.Request.Action != "do-remove") throw new InvalidOperationException("Removal inline confirmation missing.");
            Capture("removal-inline-only", this, 1);
            var removalToken = actions.Pending.Token; actions.CancelConfirmation(); RenderPage();
            if (actions.TryConfirm(removalToken, page, out _)) throw new InvalidOperationException("Cancelled removal token reused.");
            // Genuine preference persistence, separate synthetic runtime file; no production settings changed.
            Navigate("settings"); RenderPage(); UpdateLayout();
            var choice = Descendants<ComboBox>(PageHost).Single(x => x.Name == "LanguageChoice");
            choice.SelectedIndex = 0;
            UpdateLayout();
            choice = Descendants<ComboBox>(PageHost).Single(x => x.Name == "LanguageChoice");
            choice.SelectedIndex = 1;
            if (L.Language != "en" || UserPreferences.Load(PreferencesPath).Language != "en") throw new InvalidOperationException("Live language switch failed.");
            new UserPreferences("en", true).Save(PreferencesPath);
            if (UserPreferences.Load(PreferencesPath) != new UserPreferences("en", true)) throw new InvalidOperationException("Preferences round trip failed.");
            StartupRing.SetActive(true, true);
            if (StartupRing.RenderTransform.HasAnimatedProperties) throw new InvalidOperationException("Reduced-motion ring animated.");
            StartupRing.SetActive(false, true);
            // Lifecycle presentation only; never invoke destructive recovery from a GUI smoke run.
            preferences = new("ru", true); ApplyPreferences(); DecorateNavigation();
            Width = 1440; Height = 940; VisualTreeHelper.SetRootDpi(this, originalDpi);
            Navigate("recovery"); RenderPage();
            if (!actions.TryBegin(new("recovery", "force", "Recovery synthetic lifecycle"))) throw new InvalidOperationException("Synthetic lifecycle did not begin.");
            foreach (string stage in new[] { "Stopping IPBan service", "Waiting for IPBan process", "Waiting for file handles", "Files released" })
            {
                actions.Progress(L.Display(stage)); UpdateActionViews(); UpdateLayout();
                await Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
                if (!Descendants<TextBlock>(CurrentOperation).Any(x => x.Text == L.Display(stage)))
                    throw new InvalidOperationException("Current Operation missed lifecycle stage: " + stage);
                Capture("p0-lifecycle-" + stage.Replace(' ', '-'), this, 1);
            }
            string lockError = new Core.LifecycleException("Waiting for file handles", @"C:\Program Files\IPBan\ipban.sqlite", true).Message;
            actions.Complete(UiActionPhase.Error, lockError); RenderPage(); UpdateActionViews(); UpdateLayout();
            if (!CurrentOperation.ToolTip.ToString()!.Contains(@"C:\Program Files\IPBan\ipban.sqlite", StringComparison.Ordinal) ||
                !Descendants<TextBlock>(CurrentOperation).Any(x => x.Text.Contains("База данных остаётся занятой", StringComparison.Ordinal)))
                throw new InvalidOperationException("Inline lock failure/path missing.");
            Capture("p0-lock-inline-error", this, 1);
            actions.Report(UiActionPhase.Info, L.Get("UI058"), "RFC 5737 synthetic fixture", "home");
            if (failures.Count != 0) throw new InvalidOperationException(string.Join("\n", failures));
            preferences = new("ru"); ApplyPreferences(); DecorateNavigation();
            Width = 1440; Height = 940; VisualTreeHelper.SetRootDpi(this, originalDpi);
            Navigate("home"); UpdateHeader(); RenderPage(); UpdateLayout();
            await Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
            Capture("home-master-candidate", this, 1);
            File.WriteAllText(Path.Combine(directory, "verification.json"), JsonSerializer.Serialize(new
            { Result = "PASS", SourceSHA256 = App.ExecutableHash(), Matrix = checks, FixtureOnly = true, ReadOnly = true, DpiMethod = "WPF SetRootDpi + real layout + RenderTargetBitmap; physical monitor switching not tested", Failures = failures }, new JsonSerializerOptions { WriteIndented = true }));
        }
        catch (Exception ex)
        {
            manager.ApplicationLog.Exception("Phase04 smoke", ex);
            File.WriteAllText(Path.Combine(directory, "verification.json"), JsonSerializer.Serialize(new { Result = "FAIL", Error = ex.Message, Stack = ex.StackTrace, Matrix = checks, Failures = failures }));
        }
        finally
        {
            VisualTreeHelper.SetRootDpi(this, originalDpi);
            if (exitAfterSmoke) Close();
        }
        void Capture(string name, FrameworkElement element, double scale)
        {
            var bitmap = new RenderTargetBitmap((int)Math.Ceiling(element.ActualWidth * scale), (int)Math.Ceiling(element.ActualHeight * scale), 96 * scale, 96 * scale, PixelFormats.Pbgra32);
            bitmap.Render(element); var encoder = new PngBitmapEncoder(); encoder.Frames.Add(BitmapFrame.Create(bitmap));
            using var file = File.Create(Path.Combine(directory, name + ".png")); encoder.Save(file);
        }
        void CheckHeaderLayout(string stage)
        {
            CheckBrandingGeometry();
            foreach (var text in Descendants<TextBlock>(HeaderSurface).Where(x => x.IsVisible))
            {
                var desired = new TextBlock { Text = text.Text, FontFamily = text.FontFamily, FontSize = text.FontSize, FontWeight = text.FontWeight };
                desired.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
                var bounds = text.TransformToAncestor(HeaderSurface).TransformBounds(new Rect(text.RenderSize));
                if (desired.DesiredSize.Width > text.ActualWidth + 2 || desired.DesiredSize.Height > text.ActualHeight + 2 ||
                    bounds.X < -1 || bounds.Y < -1 || bounds.Right > HeaderSurface.ActualWidth + 1 || bounds.Bottom > HeaderSurface.ActualHeight + 1)
                    failures.Add(stage + ": header text clipped " + text.Text);
            }
            foreach (FrameworkElement element in new FrameworkElement[] { HeaderLogo, SidebarLogo, CaptionButtons })
            {
                var bounds = element.TransformToAncestor(this).TransformBounds(new Rect(element.RenderSize));
                // DesiredSize includes Margin, ActualWidth/Height do not.
                if (bounds.Right > ActualWidth || bounds.Bottom > ActualHeight ||
                    element.ActualWidth + element.Margin.Left + element.Margin.Right < element.DesiredSize.Width - 1 ||
                    element.ActualHeight + element.Margin.Top + element.Margin.Bottom < element.DesiredSize.Height - 1)
                    failures.Add(stage + ": branding/caption clipped " + element.Name);
            }
        }
    }
}
