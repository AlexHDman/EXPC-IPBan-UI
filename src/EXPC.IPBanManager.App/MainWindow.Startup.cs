using EXPC.IPBanManager.Infrastructure.Windows;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;

namespace EXPC.IPBanManager.App;

public partial class MainWindow
{
    private bool initializationRunning;
    private async Task InitializeStartupAsync()
    {
        if (initializationRunning) return;
        initializationRunning = true;
        startup.Begin(); UpdateHeader(); RenderPage();
        manager.Log("INFO", "Startup initialization");
        BeginStartupAudit();
        try
        {
            // Render the real first frame before any potentially expensive read-only probe.
            await Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
            await CaptureStartupAsync("initializing");
            var progress = new Progress<ProbeStage>(stage =>
            {
                if (!startup.IsBusy) return;
                var step = stage switch
                {
                    ProbeStage.Service => (L.Get("UI149"), "Checking IPBan service"),
                    ProbeStage.Config => (L.Get("UI150"), "Checking config"),
                    ProbeStage.Firewall => (L.Get("UI151"), "Checking firewall"),
                    _ => (L.Get("UI152"), "Checking telemetry")
                };
                StartupStepChanged(step.Item1, step.Item2);
            });
            snapshot = await manager.Probe.ReadAsync(true, snapshot, progress);
            if (snapshot.Error.Length > 0) throw new InvalidOperationException("Startup probe could not complete: " + snapshot.Error);
            StartupStepChanged(L.Get("UI153"), "Loading Whitelist");
            LoadPreset();
            StartupStepChanged(L.Get("UI154"), "Checking Recovery state");
            LogSnapshot(); heavyAt = DateTime.UtcNow;
            startup.Complete(true);
            manager.Log("INFO", "Startup diagnostics completed");
            manager.Log(snapshot.Overall == "PROTECTED" ? "PASS" : "INFO", "Final state: " + snapshot.Overall);
            actions.Report(UiActionPhase.Info, L.Get("UI155"), L.Get("UI156"), page);
        }
        catch (Exception ex)
        {
            startup.Complete(false);
            manager.ApplicationLog.Exception("Startup diagnostics", ex);
            manager.Log("ERROR", "Startup diagnostics failed; final state not verified.");
        }
        finally
        {
            initializationRunning = false;
            UpdateHeader(); RenderPage(); UpdateActionViews();
            await CompleteStartupAuditAsync();
        }
    }
    private void StartupStepChanged(string step, string logText)
    {
        startup.Checking(step); manager.Log("INFO", logText);
        UpdateHeader(); RenderPage(); UpdateActionViews();
    }
    private void RenderStartup()
    {
        var body = new StackPanel { Margin = new Thickness(4, 18, 4, 20) };
        body.Children.Add(Text(startup.IsBusy ? L.Get("Starting") : startup.Badge, 30, startup.IsBusy ? "#EABA60" : "#D77780"));
        body.Children.Add(Text(startup.Step, 16));
        body.Children.Add(Text(L.Get("UI157"), 13, "#92ADB7"));
        if (!startup.IsBusy)
        {
            var retry = new Button { Content = L.Get("UI158"), Style = (Style)FindResource("Primary"), HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 16, 0, 0) };
            retry.Click += async (_, _) => { await InitializeStartupAsync(); if (startup.CanUseState && !smoke) timer.Start(); };
            body.Children.Add(retry);
        }
        PageHost.Children.Add(Card(L.Get("UI159"), body));
    }
}
