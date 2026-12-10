using System.IO;
using System.Security.Cryptography;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace EXPC.IPBanManager.App;

public partial class LogWindow
{
    // Test-only entry point. Both inputs must be synthetic fixtures under the supplied verification directory.
    // Clipboard and the OS file chooser are deliberately not invoked by this automation.
    public async Task<IReadOnlyList<string>> VerifySmokeAsync(string directory)
    {
        if (!smoke) throw new InvalidOperationException("Viewer verification requires explicit smoke mode.");
        string root = Path.GetFullPath(directory).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
        string application = reader.GetPath(LogSource.Application), native = reader.GetPath(LogSource.Native);
        if (!Path.GetFullPath(application).StartsWith(root, StringComparison.OrdinalIgnoreCase)
            || !Path.GetFullPath(native).StartsWith(root, StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("Only in-root synthetic log fixtures can be captured.");
        Directory.CreateDirectory(directory);
        var checks = new List<string>();
        byte[] initialHash = SHA256.HashData(await File.ReadAllBytesAsync(application));
        byte[]? initialNativeHash = File.Exists(native) ? SHA256.HashData(await File.ReadAllBytesAsync(native)) : null;
        FollowToggle.IsChecked = false;
        SelectSource(LogSource.Application);
        await RefreshAsync(true);
        Require(displayed.Count > 0, "EXPC log loaded");
        CopyAllButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent, CopyAllButton));
        Require(smokeClipboard == displayedText && smokeClipboard.Length > 0, "Copy All selected text through clipboard adapter");
        CopyErrorsButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent, CopyErrorsButton));
        Require(smokeClipboard == displayedErrors && smokeClipboard.Length > 0, "Copy Errors semantic selected text through clipboard adapter");
        await CaptureAsync("LogViewer-application");

        Filters.SelectedIndex = 1;
        await ApplyFilterAsync();
        Require(displayed.Count > 0 && displayed.All(x => x.IsProblem), "Errors filter");
        SearchBox.Text = "ERROR";
        searchTimer.Stop();
        await ApplyFilterAsync();
        Require(displayed.Count > 0 && displayed.All(x => x.Raw.Contains("ERROR", StringComparison.OrdinalIgnoreCase)), "Search filter");
        string selectedForExport = displayedText;
        await SaveSelectionAsync(Path.Combine(directory, "log-viewer-filtered-export.txt"), selectedForExport);
        Require(await File.ReadAllTextAsync(Path.Combine(directory, "log-viewer-filtered-export.txt")) == selectedForExport, "Save filtered selection through production export helper");
        await RefreshAsync(true);
        Require(Source == LogSource.Application && Filter == LogFilter.Errors && SearchBox.Text == "ERROR", "Refresh preserves source/filter/search");

        ClearButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent, ClearButton));
        Require(displayed.Count == 0 && viewCleared, "Clear View clears UI and pauses follow");
        byte[] hashAfterClear = SHA256.HashData(await File.ReadAllBytesAsync(application));
        Require(initialHash.SequenceEqual(hashAfterClear), "Clear View never changes source file");
        await CaptureAsync("LogViewer-clear-view");
        SearchBox.Clear(); searchTimer.Stop(); Filters.SelectedIndex = 0;
        await ApplyFilterAsync();
        Require(displayed.Count == 0, "Changing filter does not undo Clear View");
        await RefreshAsync(true);
        Require(displayed.Count > 0 && !viewCleared, "Refresh restores source after Clear View");

        SelectSource(LogSource.Native);
        await RefreshAsync(true);
        if (!File.Exists(native))
        {
            Require(displayed.Count == 0 && EmptyText.Text == L.Get("NativeUnavailable"), "Missing native log inline unavailable");
            await CaptureAsync("LogViewer-native-unavailable");
        }
        else
        {
            Require(displayed.Count > 0 && Source == LogSource.Native, "Native source tab");
            Require(displayed.Any(x => x.Raw.Contains("WARN", StringComparison.OrdinalIgnoreCase) && !x.IsProblem), "Normal native WARN is not a problem");
            await CaptureAsync("LogViewer-native");
            foreach (int index in new[] { 2, 3, 4 })
            {
                Filters.SelectedIndex = index;
                await ApplyFilterAsync();
                Require(displayed.Count > 0, "Native " + Filter + " filter");
            }
            Filters.SelectedIndex = 0;
            await ApplyFilterAsync();
            if (displayed.FirstOrDefault(x => x.IsLongMessage) is { } longLine)
            {
                EntryGrid.SelectedItem = longLine;
                Require(SelectedDetail.Text.Length <= 1700, "Structured long-line preview is bounded");
                ExpandLineButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent, ExpandLineButton));
                Require(RawToggle.IsChecked == true && rawOverride == longLine.Raw + longLine.LineEnding, "Long-line expansion retains exact raw content");
                Require(RawText.Text.Length <= RawPageCharacters, "Raw viewport is bounded");
                UpdateLayout();
                Require(RawText.LineCount == 1, "Raw single source line remains one visual line");
                await CaptureAsync("LogViewer-native-raw");
                if (rawOverride.Length > RawPageCharacters)
                {
                    RawNext.RaiseEvent(new RoutedEventArgs(Button.ClickEvent, RawNext));
                    Require(rawOffset == RawPageCharacters, "Raw next fragment");
                    RawBack.RaiseEvent(new RoutedEventArgs(Button.ClickEvent, RawBack));
                    Require(rawOffset == 0, "Raw previous fragment");
                }
                RawToggle.IsChecked = false;
            }
        }
        string missingNative = Path.Combine(directory, "missing-native.txt");
        Require(!File.Exists(missingNative), "Missing-native fixture path starts absent");
        var missingWindow = new LogWindow(application, missingNative, diagnostics: null, smoke: true) { Owner = Owner };
        try
        {
            missingWindow.Show();
            await Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
            missingWindow.SelectSource(LogSource.Native);
            await missingWindow.RefreshAsync();
            Require(missingWindow.displayed.Count == 0 && missingWindow.EmptyText.Text == L.Get("NativeUnavailable"),
                "Second viewer reports missing native log inline");
            Require(!File.Exists(missingNative), "Missing native read never creates source file");
            await CaptureAsync("LogViewer-native-unavailable", missingWindow);
        }
        finally { missingWindow.Close(); }

        Width = MinWidth; Height = MinHeight;
        await CaptureAsync("LogViewer-minimum");
        Require(ViewerStatus.TransformToAncestor(this).Transform(new Point()).Y + ViewerStatus.ActualHeight < ActualHeight,
            "Minimum-size status remains inside window");
        Require(EntryGrid.ActualHeight > 0, "Minimum-size structured viewport remains available");
        byte[] finalHash = SHA256.HashData(await File.ReadAllBytesAsync(application));
        Require(initialHash.SequenceEqual(finalHash), "All viewer checks preserve application source");
        if (initialNativeHash != null)
        {
            byte[] finalNativeHash = SHA256.HashData(await File.ReadAllBytesAsync(native));
            Require(initialNativeHash.SequenceEqual(finalNativeHash), "All viewer checks preserve native source");
        }
        Width = 1240; Height = 780;
        SetStatus(UiActionPhase.Success, "Проверки viewer завершены", "Synthetic fixtures only. Реальные журналы и буфер обмена не изменялись.");
        return checks;

        void Require(bool condition, string check)
        {
            if (!condition) throw new InvalidOperationException("Log viewer smoke failed: " + check);
            checks.Add(check);
        }
        async Task CaptureAsync(string name, Window? target = null)
        {
            target ??= this;
            target.UpdateLayout();
            await Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
            await Task.Delay(100);
            target.UpdateLayout();
            var bitmap = new RenderTargetBitmap((int)target.ActualWidth, (int)target.ActualHeight, 96, 96, PixelFormats.Pbgra32);
            bitmap.Render(target);
            var encoder = new PngBitmapEncoder(); encoder.Frames.Add(BitmapFrame.Create(bitmap));
            using var output = File.Create(Path.Combine(directory, name + ".png")); encoder.Save(output);
        }
    }
}
