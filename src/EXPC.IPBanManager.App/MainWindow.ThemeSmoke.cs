using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace EXPC.IPBanManager.App;

public partial class MainWindow
{
    private async Task RunThemeSmokeAsync()
    {
        string directory = Path.Combine(App.VerificationDirectory, "p0-dark-nav");
        Directory.CreateDirectory(directory);
        var failures = new HashSet<string>();
        var matrix = new List<object>();
        int frames = 0;
        string stage = "startup";
        bool busyObserved = false;
        void Audit()
        {
            frames++;
            foreach (string surface in ThemeRuntimeAudit.LightSurfaces(this)) failures.Add(stage + ": " + surface);
            if (fullLogWindow?.IsLoaded == true)
                foreach (string surface in ThemeRuntimeAudit.LightSurfaces(fullLogWindow)) failures.Add("viewer/" + stage + ": " + surface);
            if (executing)
            {
                busyObserved = true;
                if (!Navigation.IsEnabled || Navigation.IsHitTestVisible)
                    failures.Add(stage + ": busy must retain IsEnabled and block pointer input");
            }
        }
        EventHandler handler = (_, _) => Audit();
        CompositionTarget.Rendering += handler;
        try
        {
            operationFrameProbe = async () =>
            {
                Audit();
                await Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
                await Task.Delay(180);
                Audit();
                if (renderingFixtures) Capture("busy-" + actions.Current.Action);
            };
            // Real safe operation paths. Never persist screenshots of live runtime addresses.
            foreach (string target in new[] { "home", "install", "profile", "check", "whitelist", "blocked", "recent", "update", "recovery", "service", "settings" })
            {
                stage = "live navigation/" + target;
                Navigate(target);
                await refreshGate.WaitAsync(); refreshGate.Release();
                await FrameAsync();
                matrix.Add(new { Stage = stage, Kind = "real read-only navigation" });
            }
            foreach (var item in new[] { ("check", "refresh"), ("update", "latest"), ("service", "refresh"),
                ("whitelist", "refresh"), ("blocked", "refresh"), ("recovery", "refresh") })
            {
                Navigate(item.Item1);
                await refreshGate.WaitAsync(); refreshGate.Release();
                stage = "live " + item.Item1 + "/" + item.Item2;
                var request = new UiActionRequest(page, item.Item2, "Read-only theme verification");
                if (!actions.TryBegin(request)) throw new InvalidOperationException("Read-only action did not begin.");
                await ExecuteRequestAsync(request);
                await FrameAsync();
                matrix.Add(new { Stage = stage, Kind = "real read-only operation", Result = actions.Current.Phase.ToString() });
            }

            // Mutations exercise exactly the same shared entry/finally busy path, stopped by smoke guard.
            renderingFixtures = true; drafts.Clear(); input = null; table = null;
            snapshot = HealthyFixture(); preset = ["192.0.2.10"]; presetError = "";
            Logs.Clear(); Logs.Add(new(DateTime.Now.ToString("HH:mm:ss"), "INFO", "Synthetic theme matrix · no production changes"));
            UpdateHeader();
            foreach (var item in new[] { ("install", "do-install"), ("update", "do-update"), ("profile", "do-profile"),
                ("whitelist", "apply-preset"), ("blocked", "do-unban"), ("service", "do-service"), ("recovery", "repair"),
                ("recovery", "reinstall"), ("recovery", "force"), ("recovery", "do-remove"), ("service", "do-restart") })
            {
                Navigate(item.Item1); RenderPage();
                stage = "simulated busy/" + item.Item2;
                var request = new UiActionRequest(page, item.Item2, "Synthetic busy · " + item.Item2);
                if (!actions.TryBegin(request)) throw new InvalidOperationException("Simulated action did not begin.");
                await ExecuteRequestAsync(request);
                if (actions.Current.Phase != UiActionPhase.Warning || executing)
                    throw new InvalidOperationException("Read-only guard or cleanup failed.");
                await FrameAsync();
                matrix.Add(new { Stage = stage, Kind = "same busy path; mutation blocked" });
            }
            foreach (var phase in new[] { UiActionPhase.Idle, UiActionPhase.Success, UiActionPhase.Info, UiActionPhase.Warning, UiActionPhase.Error })
            {
                stage = "terminal/" + phase;
                actions.Report(phase, "Synthetic " + phase, "Theme state only", page);
                RenderPage(); await FrameAsync();
                matrix.Add(new { Stage = stage, Kind = "presentation state" });
            }
            foreach (bool enabled in new[] { false, true })
            {
                stage = "explicit navigation IsEnabled=" + enabled;
                Navigation.IsEnabled = enabled;
                await FrameAsync(); Capture("navigation-" + (enabled ? "enabled" : "disabled"));
                matrix.Add(new { Stage = stage, Kind = "disabled-template defense" });
            }
            stage = "inline confirmation";
            Navigate("recovery"); RenderPage(); ClickAction("force");
            await FrameAsync(); Capture("inline-confirmation");
            actions.CancelConfirmation(); RenderPage();

            // Integrated primary full-log button, synthetic sources only for captures/export tests.
            logFixtureDirectory = Path.Combine(App.VerificationDirectory, "log-viewer");
            Directory.CreateDirectory(logFixtureDirectory);
            await File.WriteAllTextAsync(Path.Combine(logFixtureDirectory, "application.txt"),
                "2026-10-03T18:50:25+03:00 INFO Application started\r\n" +
                "2026-10-03T18:50:26+03:00 PASS Synthetic verification completed\r\n" +
                "2026-10-03T18:50:27+03:00 WARNING Synthetic attention\r\n" +
                "2026-10-03T18:50:28+03:00 ERROR Synthetic config write failed\r\n");
            await File.WriteAllTextAsync(Path.Combine(logFixtureDirectory, "native.txt"),
                "2026-10-03 18:50:25|WARN|IPBan|Initializing service\r\n" +
                "2026-10-03 18:50:26|WARN|IPBan|Starting service\r\n" +
                "2026-10-03 18:50:27|WARN|IPBan|Login succeeded: 192.0.2.10\r\n" +
                "2026-10-03 18:50:28|WARN|IPBan|Banning ip address: 203.0.113.30; Ban duration 24:00:00\r\n" +
                "2026-10-03 18:50:29|WARN|IPBan|Login failure: 203.0.113.30\r\n" +
                "2026-10-03 18:50:30|ERROR|IPBan|Synthetic operation failure\r\n" +
                "2026-10-03 18:50:31|INFO|IPBan|" + new string('q', 70000) + "\r\n");
            stage = "integrated viewer";
            OpenLog_Click(this, new RoutedEventArgs());
            var viewer = fullLogWindow ?? throw new InvalidOperationException("Primary full log did not create viewer.");
            if (!IsEnabled || !viewer.IsVisible || viewer.Owner != this) throw new InvalidOperationException("Viewer must be owned and non-modal.");
            var viewerChecks = (await viewer.VerifySmokeAsync(logFixtureDirectory)).ToList();
            preferences = preferences with { Language = "en" }; ApplyPreferences(); DecorateNavigation(); viewer.RefreshLanguage();
            viewerChecks.AddRange(await viewer.VerifySmokeAsync(logFixtureDirectory));
            preferences = preferences with { Language = "ru" }; ApplyPreferences(); DecorateNavigation();
            await FrameAsync();
            viewer.Close();
            Navigate("home"); RenderPage(); await FrameAsync(); Capture("final-dark-home");
            if (!busyObserved || frames == 0 || failures.Count != 0)
                throw new InvalidOperationException("Theme runtime audit failed: " + string.Join("; ", failures));
            File.WriteAllText(Path.Combine(directory, "verification.json"), JsonSerializer.Serialize(new
            {
                Result = "PASS", SourceSHA256 = App.ExecutableHash(), Frames = frames, WhiteSurfaces = failures.Count, BusyObserved = busyObserved,
                Matrix = matrix, ViewerChecks = viewerChecks, BackendMutations = 0,
                Captures = "Synthetic fixtures only", DesktopAutomation = "Own WPF instrumentation; physical clipboard, Save As and monitor switching not exercised"
            }, new JsonSerializerOptions { WriteIndented = true }));
        }
        catch (Exception ex)
        {
            manager.ApplicationLog.Exception("Theme runtime smoke", ex);
            File.WriteAllText(Path.Combine(directory, "verification.json"), JsonSerializer.Serialize(new
            { Result = "FAIL", Frames = frames, Error = ex.GetType().Name, ex.Message, Failures = failures.ToArray(), Matrix = matrix },
            new JsonSerializerOptions { WriteIndented = true }));
        }
        finally
        {
            CompositionTarget.Rendering -= handler;
            operationFrameProbe = null;
            executing = false; Navigation.IsEnabled = true; SetOperationInteraction(false);
            fullLogWindow?.Close();
            IsHitTestVisible = true;
        }
        if (exitAfterSmoke) Close();

        async Task FrameAsync()
        {
            UpdateLayout(); Audit();
            await Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
            await Task.Delay(120); Audit();
        }
        void Capture(string name)
        {
            if (!renderingFixtures) throw new InvalidOperationException("Live snapshot capture is prohibited.");
            UpdateLayout();
            var bitmap = new RenderTargetBitmap((int)ActualWidth, (int)ActualHeight, 96, 96, PixelFormats.Pbgra32);
            bitmap.Render(this); var png = new PngBitmapEncoder(); png.Frames.Add(BitmapFrame.Create(bitmap));
            using var file = File.Create(Path.Combine(directory, name + ".png")); png.Save(file);
        }
    }
}
