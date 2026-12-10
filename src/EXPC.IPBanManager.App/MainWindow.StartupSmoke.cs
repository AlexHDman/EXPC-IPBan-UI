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
    private readonly List<string> startupFailures = [];
    private readonly HashSet<string> startupBadges = [];
    private int startupSamples;
    private EventHandler? startupAudit;
    private void BeginStartupAudit()
    {
        if (!smoke) return;
        startupFailures.Clear(); startupBadges.Clear(); startupSamples = 0;
        startupAudit = (_, _) =>
        {
            if (!startup.IsBusy) return;
            startupSamples++; startupBadges.Add(HeaderBadge.Text);
            if (HeaderBadge.Text != L.Get("Starting")) startupFailures.Add("Premature final header");
            if (!StartupRing.IsVisible || !StartupRing.RenderTransform.HasAnimatedProperties) startupFailures.Add("Amber ring not animated");
            if (Descendants<TextBlock>(PageHost).Any(x => x.Text.Contains("NOT INSTALLED") || x.Text.Contains("PROTECTED") || x.Text.Contains("BROKEN"))) startupFailures.Add("Premature final page");
            if (Descendants<Button>(PageHost).Any(x => x.IsEnabled)) startupFailures.Add("Conflicting startup action");
            startupFailures.AddRange(ThemeRuntimeAudit.LightSurfaces(this));
        };
        CompositionTarget.Rendering += startupAudit;
    }
    private async Task CaptureStartupAsync(string name)
    {
        if (!smoke || startup.CanUseState) return; // Startup placeholders only; never capture a live Snapshot.
        await Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
        UpdateLayout();
        var directory = Path.Combine(App.VerificationDirectory, "phase03-startup"); Directory.CreateDirectory(directory);
        var bitmap = new RenderTargetBitmap((int)ActualWidth, (int)ActualHeight, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(this); var encoder = new PngBitmapEncoder(); encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using var output = File.Create(Path.Combine(directory, name + ".png")); encoder.Save(output);
    }
    private Task CompleteStartupAuditAsync()
    {
        if (!smoke) return Task.CompletedTask;
        CompositionTarget.Rendering -= startupAudit;
        if (startupSamples == 0) startupFailures.Add("No initial rendered frame observed");
        if (!startup.CanUseState) startupFailures.Add("Real startup diagnostics did not reach Ready");
        if (StartupRing.Visibility != Visibility.Collapsed || StartupRing.RenderTransform.HasAnimatedProperties) startupFailures.Add("Ring did not stop on completion");
        if (startup.CanUseState && HeaderBadge.Text != L.Display(StatusPresentation.Overall(snapshot).Text)) startupFailures.Add("Verified result not shown");
        var directory = Path.Combine(App.VerificationDirectory, "phase03-startup"); Directory.CreateDirectory(directory);
        File.WriteAllText(Path.Combine(directory, "verification.json"), JsonSerializer.Serialize(new
        { Result = startupFailures.Count == 0 ? "PASS" : "FAIL", Samples = startupSamples, Badges = startupBadges, FinalPhase = startup.Phase.ToString(), Failures = startupFailures.Distinct().ToArray(), ReadOnly = true }, new JsonSerializerOptions { WriteIndented = true }));
        return Task.CompletedTask;
    }
}
