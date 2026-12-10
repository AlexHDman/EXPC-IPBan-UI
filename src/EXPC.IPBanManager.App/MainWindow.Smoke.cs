using EXPC.IPBanManager.Core;
using System.IO;
using System.Security.Principal;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace EXPC.IPBanManager.App;

public partial class MainWindow
{
    // Explicit read-only acceptance mode. Never capture a live Snapshot containing private addresses.
    // The actual WPF controls are rendered with clearly labelled documentation-only fixtures.
    private async Task RunRenderSmokeAsync()
    {
        var liveState = snapshot.Classification.ToString();
        var liveService = snapshot.Service.State;
        var liveProbeSucceeded = snapshot.Error.Length == 0;
        var liveFirewallReadable = snapshot.Firewall.Readable;
        renderingFixtures = true;
        drafts.Clear(); input = null; table = null;
        await Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
        var directory = App.VerificationDirectory;
        Directory.CreateDirectory(directory);
        var rendered = new List<string>();
        var checks = new List<string>();
        try
        {
            snapshot = HealthyFixture();
            preset = ["192.0.2.10", "203.0.113.30"]; presetError = "";
            available = new("4.2.0", DateTimeOffset.UtcNow);
            Logs.Clear();
            Logs.Add(new(DateTime.Now.ToString("HH:mm:ss"), "INFO", "Synthetic render · no production changes"));
            Logs.Add(new(DateTime.Now.ToString("HH:mm:ss"), "PASS", "Application startup / read-only probe completed"));
            UpdateHeader();
            foreach (var key in new[] { "home", "install", "profile", "check", "whitelist", "blocked", "recent", "update", "recovery", "service", "settings" })
            {
                Navigate(key); RenderPage();
                await CaptureAsync("Phase02-" + key);
                rendered.Add(key);
                AssertNoRawBooleans();
            }
            // Exercise real routine buttons; the readonly execution guard prevents mutations.
            Navigate("service"); RenderPage();
            ClickAction("do-service");
            await Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
            if (actions.Pending != null || actions.Current.Action != "do-service" || actions.Current.Phase != UiActionPhase.Warning)
                throw new InvalidOperationException("Routine service action did not execute directly through readonly guard.");
            checks.Add("Routine service action starts directly; readonly mutation guard retained");
            Navigate("whitelist"); RenderPage();
            whitelistTarget!.SelectedIndex = 1;
            input!.Text = "192.0.2.50";
            ClickAction("add-white");
            await Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
            if (actions.Pending != null || actions.Current.Action != "add-white")
                throw new InvalidOperationException("Whitelist action did not execute directly.");
            Navigate("blocked");
            if (actions.Pending != null) throw new InvalidOperationException("Navigation retained stale confirmation.");
            Navigate("whitelist");
            if (input!.Text != "192.0.2.50") throw new InvalidOperationException("Input draft was lost.");
            drafts.Clear(); targetIndex = 0; input.Text = ""; RenderPage();
            checks.Add("Whitelist source selection / direct action / draft preservation");
            Navigate("recovery"); RenderPage(); ClickAction("force");
            if (actions.Pending is not { Danger: true }) throw new InvalidOperationException("Force requires inline danger confirmation.");
            await CaptureAsync("Phase02-force-confirmation");
            await ConfirmAsync(actions.Pending.Token);
            if (actions.Current.Phase != UiActionPhase.Warning || actions.IsBusy || executing)
                throw new InvalidOperationException("Read-only guard failed to stop mutation.");
            checks.Add("Force inline confirmation and read-only execution guard");
            Navigate("profile"); RenderPage();
            if (!actions.TryBegin(new(page, "fixture", "Применение 6-24-30"))) throw new InvalidOperationException("Working fixture failed.");
            actions.Progress("Synthetic Working state · ожидание остановки службы");
            RenderPage(); await CaptureAsync("Phase02-working");
            actions.Complete(UiActionPhase.Error, "Synthetic error state · исходный config подтверждён; запуск отменён.");
            RenderPage(); await CaptureAsync("Phase02-error");
            checks.Add("Working indeterminate and inline Error rendering");
            // Distinct fixtures exercise the real page render for common field states.
            snapshot = new Snapshot(); UpdateHeader(); Navigate("home"); RenderPage(); await CaptureAsync("Phase02-not-installed");
            snapshot = HealthyFixture() with { ConfigValid = false }; UpdateHeader(); Navigate("recovery"); RenderPage(); await CaptureAsync("Phase02-broken-config");
            snapshot = HealthyFixture() with { PendingReboot = true }; UpdateHeader(); Navigate("recovery"); RenderPage(); await CaptureAsync("Phase03-pending-reboot");
            if (!Descendants<TextBlock>(PageHost).Any(x => x.Text.Contains(L.Get("UI000"))) ||
                !Descendants<TextBlock>(PageHost).Any(x => x.Text.Contains(L.Get("UI003"))))
                throw new InvalidOperationException("Reboot explanation incomplete.");
            checks.Add("Pending reboot: explicit reason/status/next action; recovery controls remain blocked");
            snapshot = HealthyFixture() with { Service = HealthyFixture().Service with { State = "Stopped" } };
            UpdateHeader(); Navigate("service"); RenderPage(); await CaptureAsync("Phase02-service-stopped");
            snapshot = HealthyFixture(); UpdateHeader(); Navigate("whitelist"); RenderPage();
            actions.Report(UiActionPhase.Success, "Личный список", "Synthetic result: адрес добавлен.", page, "fixture");
            UpdateActionViews(); await CaptureAsync("Phase02-inline-result");
            WindowState = WindowState.Normal; Width = MinWidth; Height = MinHeight;
            foreach (var key in new[] { "home", "whitelist", "recovery" })
            { Navigate(key); RenderPage(); await CaptureAsync("Phase02-minimum-" + key); CheckFixedLayout(); }
            checks.Add("Minimum-size fixed footer / operation / log");
            startup.Begin(); startup.Checking("Synthetic failed probe"); startup.Complete(false);
            UpdateHeader(); RenderPage(); await CaptureAsync("Phase03-startup-error");
            if (HeaderBadge.Text != "CHECK FAILED" || StartupRing.IsVisible ||
                Descendants<Button>(PageHost).Any(x => x.Tag is string)) throw new InvalidOperationException("Startup failure exposed operations.");
            startup.Begin(); startup.Complete(true); UpdateHeader();
            checks.Add("Startup Error: inline retry, no final-state card, no conflicting action");
            Width = 1440; Height = 940;
            Logs.Clear();
            Logs.Add(new(DateTime.Now.ToString("HH:mm:ss"), "INFO", "Synthetic UI fixture · no production changes"));
            Logs.Add(new(DateTime.Now.ToString("HH:mm:ss"), "PASS", "Стартовая диагностика завершена"));
            Logs.Add(new(DateTime.Now.ToString("HH:mm:ss"), "PASS", "6-24-30 · Firewall · Whitelist проверены (sample)"));
            actions.Report(UiActionPhase.Info, "Готово", "Read-only render · synthetic data", "home", "fixture");
            Navigate("home"); RenderPage();
            await CaptureAsync("Phase02-home-final");
            using var identity = WindowsIdentity.GetCurrent();
            File.WriteAllText(Path.Combine(directory, "phase02-smoke.json"), JsonSerializer.Serialize(new
            {
                Startup = true, Elevated = new WindowsPrincipal(identity).IsInRole(WindowsBuiltInRole.Administrator),
                LiveSnapshot = liveState, LiveService = liveService, LiveProbeSucceeded = liveProbeSucceeded,
                LiveFirewallReadable = liveFirewallReadable, ReadOnly = true, FixtureOnlyCaptures = true,
                PagesRendered = rendered, IntegrationChecks = checks, Result = "PASS"
            }, new JsonSerializerOptions { WriteIndented = true }));
        }
        catch (Exception ex)
        {
            manager.ApplicationLog.Exception("Render smoke", ex);
            File.WriteAllText(Path.Combine(directory, "phase02-smoke.json"), JsonSerializer.Serialize(new { Result = "FAIL", Error = ex.GetType().Name, Message = ex.Message }));
            if (exitAfterSmoke) { Application.Current.Shutdown(2); return; }
            ReportException("Render smoke", ex);
        }
        IsHitTestVisible = true;
        if (exitAfterSmoke) Close();

        async Task CaptureAsync(string name)
        {
            UpdateLayout(); await Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
            await Task.Delay(120);
            UpdateLayout();
            var bitmap = new RenderTargetBitmap((int)ActualWidth, (int)ActualHeight, 96, 96, PixelFormats.Pbgra32);
            bitmap.Render(this);
            var encoder = new PngBitmapEncoder(); encoder.Frames.Add(BitmapFrame.Create(bitmap));
            using var file = File.Create(Path.Combine(directory, name + ".png")); encoder.Save(file);
        }
    }

    private void ClickAction(string tag)
    {
        if (tag is "force" or "do-remove")
        {
            advancedRecovery = true; RenderPage(); UpdateLayout();
        }
        UpdateLayout();
        var button = Descendants<Button>(PageHost).Single(x => x.Tag as string == tag);
        if (!button.IsEnabled) throw new InvalidOperationException("Fixture action unexpectedly disabled: " + tag);
        button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent, button));
    }
    private void AssertNoRawBooleans()
    {
        foreach (var text in Descendants<TextBlock>(PageHost).Where(x => x.IsVisible))
            if (System.Text.RegularExpressions.Regex.IsMatch(text.Text, @"\b(True|False)\b"))
                throw new InvalidOperationException("Raw boolean exposed on " + page);
    }
    private void CheckFixedLayout()
    {
        Rect Bounds(FrameworkElement e) => e.TransformToAncestor(this).TransformBounds(new Rect(e.RenderSize));
        var content = Bounds(PageHost); var log = Bounds(LogSurface); var footer = Bounds(FooterSurface);
        if (content.IntersectsWith(log) || log.Bottom > footer.Top + 1 || footer.Bottom > ActualHeight + 1 ||
            OperationSurface.IsVisible && (Bounds(OperationSurface).IntersectsWith(content) || Bounds(OperationSurface).IntersectsWith(log)))
            throw new InvalidOperationException("Fixed layout overlap.");
    }
    private static IEnumerable<T> Descendants<T>(DependencyObject root) where T : DependencyObject
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is T typed) yield return typed;
            foreach (var nested in Descendants<T>(child)) yield return nested;
        }
    }
    private static Snapshot HealthyFixture() => new()
    {
        Folder = true, Executable = true, ExecutableValid = true, Config = true, ConfigValid = true, Sqlite = true,
        Service = new(true, "Running", 1200, "Automatic (Delayed)", @"C:\Program Files\IPBan\DigitalRuby.IPBan.exe"),
        ProcessExists = true, ProcessIdentityValid = true, PolicyValid = true, Version = "4.1.0+fixture",
        Whitelist = ["192.0.2.10", "198.51.100.20"],
        Firewall = new(true, true, true, ["192.0.2.10", "198.51.100.20"], ["203.0.113.40"], true),
        Telemetry = new("12", "1500", "840"),
        Activity = new() { ObservedAt = DateTimeOffset.UtcNow, FailedLogins = 12, UniqueSources = 2, NewBans = 1,
            LastBan = DateTimeOffset.Now.AddMinutes(-2), SecurityComplete = true, NativeComplete = true,
            Events = [new(DateTimeOffset.Now.AddMinutes(-2), "203.0.113.40", ActivityStage.Ban, 6),
                new(DateTimeOffset.Now.AddMinutes(-3), "198.51.100.50", ActivityStage.Detected, 3)] },
        Recent = [new("2026-10-03 12:30:00", "203.0.113.40", "6", "24:00:00", "BANNED")]
    };
}
