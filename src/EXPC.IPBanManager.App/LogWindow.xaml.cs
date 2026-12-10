using Microsoft.Win32;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace EXPC.IPBanManager.App;

public partial class LogWindow : Window
{
    private const int RawPageCharacters = 4_096;
    private readonly LogReadService reader;
    private readonly LogViewBuffer buffer = new();
    private readonly HashSet<string> viewedSourcePaths = new(StringComparer.OrdinalIgnoreCase);
    private readonly Action<string, string>? diagnostics;
    private readonly bool smoke;
    private readonly CancellationTokenSource lifetime = new();
    private readonly DispatcherTimer followTimer = new() { Interval = TimeSpan.FromSeconds(3) };
    private readonly DispatcherTimer searchTimer = new() { Interval = TimeSpan.FromMilliseconds(180) };
    private CancellationTokenSource? readCancellation;
    private IReadOnlyList<PresentedLogEntry> displayed = [];
    private string displayedText = "", displayedErrors = "", rawOverride = "";
    private int rawOffset;
    private long readGeneration, filterGeneration;
    private bool ready, closed, reading, filtering, exporting, viewCleared, fullRequested;
    private string emptyMessage = L.Get("UI057");
    private string smokeClipboard = "";

    public LogWindow(string applicationLogPath, string nativeLogPath,
        Action<string, string>? diagnostics = null, bool smoke = false)
        : this(() => applicationLogPath, nativeLogPath, diagnostics, smoke) { }

    public LogWindow(Func<string> applicationLogPath, string nativeLogPath,
        Action<string, string>? diagnostics = null, bool smoke = false)
    {
        reader = new(applicationLogPath, nativeLogPath);
        this.diagnostics = diagnostics;
        this.smoke = smoke;
        InitializeComponent();
        SetColumnLanguage();
        ready = true;
        SourceTabs.SelectedIndex = 0;
        FollowToggle.IsChecked = !smoke;
        followTimer.Tick += async (_, _) =>
        {
            if (!closed && !reading && !filtering && !exporting && !viewCleared && FollowToggle.IsChecked == true)
                await ReloadAsync(fullRequested, automatic: true);
        };
        searchTimer.Tick += async (_, _) => { searchTimer.Stop(); await ApplyFilterAsync(); };
        SetStatus(UiActionPhase.Idle, L.Get("UI058"), L.Get("UI059"));
        UpdateButtons();
    }

    private LogSource Source => SourceTabs.SelectedIndex == 1 ? LogSource.Native : LogSource.Application;
    private LogFilter Filter => Filters.SelectedItem is ListBoxItem { Tag: string value }
        && Enum.TryParse<LogFilter>(value, out var result) ? result : LogFilter.All;

    private async void Window_Loaded(object sender, RoutedEventArgs e)
    {
        await RefreshAsync();
        if (!closed && !smoke) followTimer.Start();
    }

    public Task RefreshAsync(bool full = false) => ReloadAsync(full, automatic: false);
    public async void RefreshLanguage()
    {
        if (closed) return;
        SetColumnLanguage();
        await ApplyFilterAsync();
        UpdateButtons();
        SetStatus(UiActionPhase.Info, L.Get("UI058"), L.Get("LogFooter"));
    }
    private void SetColumnLanguage()
    {
        string[] keys = ["Time", "Level", "Source", "Message"];
        for (int i = 0; i < EntryGrid.Columns.Count; i++) EntryGrid.Columns[i].Header = L.Get(keys[i]);
    }

    public void SelectSource(LogSource source)
    {
        if (closed) return;
        SourceTabs.SelectedIndex = source == LogSource.Native ? 1 : 0;
    }

    private async Task ReloadAsync(bool full, bool automatic)
    {
        if (!ready || closed) return;
        long generation = ++readGeneration;
        readCancellation?.Cancel();
        readCancellation?.Dispose();
        readCancellation = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);
        var cancellation = readCancellation.Token;
        var source = Source;
        double scroll = FindChild<ScrollViewer>(EntryGrid)?.VerticalOffset ?? 0;
        double rawVertical = RawText.VerticalOffset, rawHorizontal = RawText.HorizontalOffset;
        string? selectedRaw = (EntryGrid.SelectedItem as PresentedLogEntry)?.Raw;
        reading = true;
        if (!automatic) viewCleared = false;
        fullRequested = full;
        UpdateButtons();
        if (!automatic) SetStatus(UiActionPhase.Working, L.Get("UI060"), full ? L.Get("UI061") : L.Get("UI062"));
        try
        {
            viewedSourcePaths.Add(reader.GetPath(source));
            var result = await reader.ReadAsync(source, full, cancellation);
            if (closed || generation != readGeneration || source != Source) return;
            SourcePath.Text = reader.GetPath(source);
            viewedSourcePaths.Add(SourcePath.Text);
            SourcePath.ToolTip = SourcePath.Text;
            buffer.Replace(result.Entries);
            emptyMessage = result.Unavailable && source == LogSource.Native ? L.Get("NativeUnavailable")
                : result.Unavailable ? L.Get("UI063") : result.Success ? L.Get("UI057") : L.Get("UI064");
            await ApplyFilterAsync();
            if (closed || generation != readGeneration) return;
            if (FollowToggle.IsChecked == true) ScrollToEnd();
            else
            {
                if (selectedRaw != null) EntryGrid.SelectedItem = displayed.FirstOrDefault(x => x.Raw == selectedRaw);
                await Dispatcher.InvokeAsync(() =>
                {
                    FindChild<ScrollViewer>(EntryGrid)?.ScrollToVerticalOffset(scroll);
                    RawText.ScrollToVerticalOffset(rawVertical);
                    RawText.ScrollToHorizontalOffset(rawHorizontal);
                }, DispatcherPriority.Loaded);
            }
            if (!result.Success)
            {
                SetStatus(result.Unavailable ? UiActionPhase.Info : UiActionPhase.Error,
                    result.Unavailable ? emptyMessage.TrimStart('—', ' ') : L.Get("UI065"), result.Message);
                if (!automatic && !result.Unavailable) LogEvent("ERROR", "read failed");
            }
            else
            {
                string scope = result.IsPartial ? L.Get("UI066") : "";
                SetStatus(result.IsPartial ? UiActionPhase.Info : UiActionPhase.Success,
                    automatic ? L.Get("UI067") : L.Get("UI068"),
                    scope + result.Message + L.Format("EntrySuffix", displayed.Count, buffer.Entries.Count));
            }
        }
        catch (OperationCanceledException) { }
        catch (Exception ex)
        {
            if (!closed && generation == readGeneration) ReportError(L.Get("UI065"), ex);
        }
        finally
        {
            if (generation == readGeneration && !closed) { reading = false; UpdateButtons(); }
        }
    }

    private async Task ApplyFilterAsync()
    {
        if (!ready || closed) return;
        long generation = ++filterGeneration;
        var entries = buffer.Entries;
        var filter = Filter;
        string search = SearchBox.Text;
        filtering = true;
        UpdateButtons();
        try
        {
            // Parsing, filtering, and full export-string creation never run on the dispatcher.
            var view = await Task.Run(() =>
            {
                var selected = LogPresentation.Select(entries, filter, search);
                return (Rows: selected, Text: LogPresentation.Content(selected), Errors: LogPresentation.ErrorsContent(selected));
            }, lifetime.Token);
            if (closed || generation != filterGeneration) return;
            displayed = view.Rows;
            displayedText = view.Text;
            displayedErrors = view.Errors;
            rawOverride = "";
            EntryGrid.ItemsSource = displayed;
            SelectedDetail.Clear();
            ExpandLineButton.Visibility = Visibility.Collapsed;
            RowCount.Text = L.Format("EntryCounts", displayed.Count, buffer.Entries.Count);
            EmptyText.Text = viewCleared ? L.Get("UI271")
                : buffer.Entries.Count != 0 && displayed.Count == 0 ? L.Get("UI272") : emptyMessage;
            EmptyPanel.Visibility = displayed.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
            if (FollowToggle.IsChecked == true) rawOffset = Math.Max(0, ((displayedText.Length - 1) / RawPageCharacters) * RawPageCharacters);
            UpdateRawPage();
        }
        catch (OperationCanceledException) { }
        catch (Exception ex) { if (!closed && generation == filterGeneration) ReportError(L.Get("UI273"), ex); }
        finally
        {
            if (generation == filterGeneration && !closed) { filtering = false; UpdateButtons(); }
        }
    }

    private async void Source_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (!ready || !IsLoaded || e.Source != SourceTabs) return;
        searchTimer.Stop();
        ClearDisplayed();
        rawOffset = 0;
        viewCleared = false;
        await RefreshAsync();
    }
    private async void Filter_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (ready && e.Source == Filters) { rawOffset = 0; await ApplyFilterAsync(); }
    }
    private void Search_Changed(object sender, TextChangedEventArgs e)
    {
        if (!ready) return;
        searchTimer.Stop(); searchTimer.Start();
    }
    private async void Refresh_Click(object sender, RoutedEventArgs e) { LogEvent("INFO", "refresh"); await RefreshAsync(fullRequested); }
    private async void Full_Click(object sender, RoutedEventArgs e) { LogEvent("INFO", "load full"); await RefreshAsync(true); }

    private void CopyAll_Click(object sender, RoutedEventArgs e) => CopyContent(displayedText, "copy all");
    private void CopyErrors_Click(object sender, RoutedEventArgs e) => CopyContent(displayedErrors, "copy problems");
    private void CopyContent(string text, string action)
    {
        if (reading || filtering) return;
        if (text.Length == 0) { SetStatus(UiActionPhase.Info, L.Get("UI274"), L.Get("UI275")); return; }
        try
        {
            if (smoke) smokeClipboard = text; else Clipboard.SetText(text);
            SetStatus(UiActionPhase.Success, L.Get("UI276"), action == "copy problems" ? L.Get("UI277") : L.Get("UI278"));
            LogEvent("INFO", action);
        }
        catch (Exception ex) { ReportError(L.Get("UI279"), ex); }
    }

    private void Clear_Click(object sender, RoutedEventArgs e)
    {
        ++readGeneration;
        readCancellation?.Cancel();
        reading = false;
        viewCleared = true;
        ClearDisplayed();
        EmptyText.Text = L.Get("UI271");
        SetStatus(UiActionPhase.Success, L.Get("UI280"), L.Get("UI281"));
        LogEvent("INFO", "clear view only");
    }

    private void ClearDisplayed()
    {
        ++filterGeneration;
        filtering = false;
        buffer.Clear();
        displayed = [];
        displayedText = displayedErrors = rawOverride = "";
        rawOffset = 0;
        EntryGrid.ItemsSource = displayed;
        SelectedDetail.Clear();
        ExpandLineButton.Visibility = Visibility.Collapsed;
        RowCount.Text = L.Get("UI282");
        EmptyPanel.Visibility = Visibility.Visible;
        UpdateRawPage();
        UpdateButtons();
    }

    private async void Save_Click(object sender, RoutedEventArgs e)
    {
        if (reading || filtering || exporting || displayedText.Length == 0) return;
        string content = displayedText;
        string prefix = Source == LogSource.Native ? "IPBan-Native-Log" : "EXPC-IPBan-Log";
        if (smoke) { SetStatus(UiActionPhase.Info, "Save As", L.Get("UI283")); return; }
        try
        {
            var picker = new SaveFileDialog
            {
                Title = L.Get("UI284"),
                FileName = prefix + "_" + DateTime.Now.ToString("yyyyMMdd_HHmmss") + ".txt",
                Filter = L.Get("UI285"), DefaultExt = ".txt",
                AddExtension = true, CheckPathExists = true, OverwritePrompt = true, RestoreDirectory = true
            };
            if (picker.ShowDialog(this) != true) { SetStatus(UiActionPhase.Info, L.Get("UI286"), L.Get("UI287")); return; }
            await SaveSelectionAsync(picker.FileName, content);
        }
        catch (Exception ex) { if (!closed) ReportError(L.Get("UI288"), ex); }
    }

    private async Task SaveSelectionAsync(string destination, string content)
    {
        if (exporting) return;
        exporting = true;
        SetStatus(UiActionPhase.Working, L.Get("UI289"), L.Get("UI290"));
        UpdateButtons();
        try
        {
            var protectedPaths = viewedSourcePaths.Append(reader.GetPath(LogSource.Application)).Append(reader.GetPath(LogSource.Native));
            await LogExport.SaveAsync(destination, content, protectedPaths, lifetime.Token);
            if (!closed) SetStatus(UiActionPhase.Success, L.Get("UI291"), L.Get("UI292"));
            LogEvent("PASS", "save displayed selection");
        }
        catch (OperationCanceledException) { }
        catch (Exception ex) { if (!closed) ReportError(L.Get("UI293"), ex); }
        finally { exporting = false; if (!closed) UpdateButtons(); }
    }

    private void Entry_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (!ready) return;
        var entry = EntryGrid.SelectedItem as PresentedLogEntry;
        SelectedDetail.Text = entry?.DisplayMessage ?? "";
        ExpandLineButton.Visibility = entry?.IsLongMessage == true ? Visibility.Visible : Visibility.Collapsed;
    }

    private void Raw_Changed(object sender, RoutedEventArgs e)
    {
        if (!ready) return;
        bool raw = RawToggle.IsChecked == true;
        StructuredPanel.Visibility = raw ? Visibility.Collapsed : Visibility.Visible;
        RawPanel.Visibility = raw ? Visibility.Visible : Visibility.Collapsed;
        if (!raw) { rawOverride = ""; RawText.Clear(); }
        else UpdateRawPage();
    }

    private void ExpandLine_Click(object sender, RoutedEventArgs e)
    {
        if (EntryGrid.SelectedItem is not PresentedLogEntry entry) return;
        rawOverride = entry.Raw + entry.LineEnding;
        rawOffset = 0;
        RawToggle.IsChecked = true;
        UpdateRawPage();
        SetStatus(UiActionPhase.Info, L.Get("UI294"), L.Get("UI295"));
    }

    private void UpdateRawPage()
    {
        if (!ready || RawToggle.IsChecked != true) return;
        string content = rawOverride.Length == 0 ? displayedText : rawOverride;
        int lastPage = Math.Max(0, ((content.Length - 1) / RawPageCharacters) * RawPageCharacters);
        rawOffset = Math.Clamp(rawOffset, 0, lastPage);
        int length = Math.Min(RawPageCharacters, content.Length - rawOffset);
        // Never put a multi-megabyte source into a TextBox. Only this bounded viewport is materialized.
        RawText.Text = content.Substring(rawOffset, length);
        RawRange.Text = (rawOverride.Length != 0 ? L.Get("UI296") : L.Get("UI297"))
            + L.Format("RawRange", content.Length == 0 ? 0 : rawOffset + 1, rawOffset + length, content.Length);
        RawBack.IsEnabled = rawOffset > 0;
        RawNext.IsEnabled = rawOffset + length < content.Length;
    }
    private void RawBack_Click(object sender, RoutedEventArgs e) { rawOffset -= RawPageCharacters; UpdateRawPage(); }
    private void RawNext_Click(object sender, RoutedEventArgs e) { rawOffset += RawPageCharacters; UpdateRawPage(); }
    private void Follow_Changed(object sender, RoutedEventArgs e)
    {
        if (!ready || FollowToggle.IsChecked != true) return;
        ScrollToEnd();
    }
    private void ScrollToEnd()
    {
        if (displayed.Count > 0) EntryGrid.ScrollIntoView(displayed[^1]);
        if (RawToggle.IsChecked == true && rawOverride.Length == 0)
        {
            rawOffset = Math.Max(0, ((displayedText.Length - 1) / RawPageCharacters) * RawPageCharacters);
            UpdateRawPage(); RawText.ScrollToEnd();
        }
    }

    private void UpdateButtons()
    {
        if (!ready) return;
        bool canUse = !reading && !filtering && !exporting;
        CopyAllButton.IsEnabled = canUse && displayedText.Length > 0;
        CopyErrorsButton.IsEnabled = canUse;
        CopyErrorsButton.ToolTip = L.Get("UI298");
        SaveButton.IsEnabled = canUse && displayedText.Length > 0;
        LoadFullButton.IsEnabled = !reading && !exporting;
        RefreshButton.IsEnabled = !reading && !exporting;
    }
    private void SetStatus(UiActionPhase phase, string title, string message)
    {
        if (!closed) ViewerStatus.Show(new(phase, title, message));
    }
    private void ReportError(string title, Exception exception)
    {
        SetStatus(UiActionPhase.Error, title, L.Get("UI299") + exception.GetType().Name + $" (0x{exception.HResult:X8}).");
        LogEvent("ERROR", title + "; " + exception.GetType().Name + $"; 0x{exception.HResult:X8}");
    }
    private void LogEvent(string level, string action)
    {
        // Never write displayed messages, search strings, destination paths, or runtime addresses to the application log.
        try { diagnostics?.Invoke(level, "Log viewer: " + action); } catch { /* Logging failure must not recurse through the viewer. */ }
    }
    private void Window_Closed(object? sender, EventArgs e)
    {
        closed = true;
        followTimer.Stop(); searchTimer.Stop();
        lifetime.Cancel(); readCancellation?.Cancel();
        readCancellation?.Dispose(); lifetime.Dispose();
    }
    private void Header_Drag(object sender, MouseButtonEventArgs e)
    {
        if (e.OriginalSource is DependencyObject source && FindParent<Button>(source) != null) return;
        if (e.ClickCount == 2) WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
        else if (e.LeftButton == MouseButtonState.Pressed) DragMove();
    }
    private void Minimize_Click(object sender, RoutedEventArgs e) => WindowState = WindowState.Minimized;
    private void Maximize_Click(object sender, RoutedEventArgs e) => WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
    private void Close_Click(object sender, RoutedEventArgs e) => Close();
    private static T? FindChild<T>(DependencyObject element) where T : DependencyObject
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(element); ++i)
        {
            var child = VisualTreeHelper.GetChild(element, i);
            if (child is T value) return value;
            if (FindChild<T>(child) is { } nested) return nested;
        }
        return null;
    }
    private static T? FindParent<T>(DependencyObject? element) where T : DependencyObject
    {
        while (element != null)
        {
            if (element is T value) return value;
            element = VisualTreeHelper.GetParent(element);
        }
        return null;
    }
}
