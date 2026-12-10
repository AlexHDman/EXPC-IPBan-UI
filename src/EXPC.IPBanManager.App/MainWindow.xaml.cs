using EXPC.IPBanManager.Core;
using EXPC.IPBanManager.Infrastructure.Windows;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace EXPC.IPBanManager.App;

public partial class MainWindow : Window
{
    public ObservableCollection<LogEntry> Logs { get; } = [];
    private readonly Infrastructure.Windows.IPBanManager manager;
    private readonly LogViewer logViewer;
    private readonly TrustedPresetStore presetStore;
    private readonly UiActionState actions = new();
    private readonly StartupState startup = new();
    private readonly DispatcherTimer timer = new() { Interval = TimeSpan.FromSeconds(5) };
    private readonly bool smoke;
    private readonly bool exitAfterSmoke;
    private readonly bool themeSmoke;
    private Func<Task>? operationFrameProbe;
    private Snapshot snapshot = new();
    private string[] preset = [];
    private readonly TrustedApplyState trustedApply = new();
    private string presetError = "", lastLoggedState = "", page = "home";
    private bool executing, autoRefresh = true, renderingFixtures;
    private readonly SemaphoreSlim refreshGate = new(1, 1);
    private DateTime heavyAt = DateTime.MinValue;
    private ReleaseInfo? available;
    private DataGrid? table;
    private TextBox? input;
    private ComboBox? whitelistTarget;
    private ActionStatusView? pageStatus;
    private StackPanel? confirmationHost;
    private TextBlock? stepView;
    private readonly List<string> operationSteps = [];
    private readonly Dictionary<string, string> drafts = [];
    private int targetIndex;
    private int navigationVersion;
    private string renderedPage = "";
    private long operationEpoch;
    private string WindowPlacementPath => smoke ? Path.Combine(App.VerificationDirectory, "window.local.json") : WindowPlacementStore.DefaultPath;

    public MainWindow(bool readOnlySmoke, ApplicationLog applicationLog, bool closeAfterSmoke = false, bool verifyTheme = false)
    {
        themeSmoke = verifyTheme;
        smoke = readOnlySmoke; exitAfterSmoke = closeAfterSmoke;
        manager = new(applicationLog); logViewer = new(applicationLog);
        presetStore = new(smoke ? Path.Combine(App.VerificationDirectory, "smoke-preset.local.json") : null);
        InitializeComponent(); DataContext = this;
        InitializePreferences();
        SourceInitialized += (_, _) =>
        {
            if (smoke && !Environment.GetCommandLineArgs().Contains("--chrome-smoke")) return;
            try
            {
                var placement = smoke ? WindowPlacementStore.Load(WindowPlacementPath) :
                    WindowPlacementStore.LoadMigrating(WindowPlacementPath, WindowPlacementStore.LegacyPath);
                if (placement != null)
                {
                    WindowStartupLocation = WindowStartupLocation.Manual;
                    WindowPlacementStore.Apply(new System.Windows.Interop.WindowInteropHelper(this).Handle, placement with { Maximized = true });
                }
            }
            catch (Exception ex) { manager.ApplicationLog.Exception("Restore window placement; using default", ex); }
        };
        ApplicationVersion.Text = "v" + typeof(App).Assembly.GetName().Version!.ToString(3);
        SizeChanged += (_, _) => { UpdateResponsiveLayout(); if (IsLoaded && !executing) { SaveDraft(); RenderPage(); } };
        Navigation.PreviewKeyDown += (_, e) => { if (executing) e.Handled = true; };
        manager.Logged += entry =>
        {
            long epoch = Interlocked.Read(ref operationEpoch);
            Dispatcher.InvokeAsync(() =>
            {
            if (renderingFixtures && !executing) return;
            if (entry.Message.StartsWith(StatusPresentation.RawPrefix, StringComparison.Ordinal)) return;
            var display = entry with { Message = StatusPresentation.UserMessage(entry.Message) };
            Logs.Add(display); while (Logs.Count > 200) Logs.RemoveAt(0);
            OperationLog.ScrollIntoView(display);
            if (executing && actions.IsBusy && epoch == Interlocked.Read(ref operationEpoch))
            {
                actions.Progress(display.Message);
                if (entry.Message.StartsWith("Profile", StringComparison.Ordinal) || entry.Message.StartsWith(L.Get("nav.whitelist"), StringComparison.Ordinal))
                {
                    operationSteps.Add((entry.Level == "PASS" ? "✓ " : entry.Level == "ERROR" ? "✕ " : "⟳ ") + StepLabel(entry.Message));
                    if (stepView != null) stepView.Text = string.Join("\n", operationSteps);
                }
                UpdateActionViews();
            }
            });
        };
        manager.Progress += (_, text) =>
        {
            long epoch = Interlocked.Read(ref operationEpoch);
            Dispatcher.InvokeAsync(() =>
            {
                if (executing && epoch == Interlocked.Read(ref operationEpoch))
                { actions.Progress(L.Display(text)); UpdateActionViews(); }
            });
        };
        timer.Tick += async (_, _) =>
        {
            if (autoRefresh && !executing && !actions.IsBusy && actions.Pending == null && !renderingFixtures)
                await RefreshAsync(DateTime.UtcNow - heavyAt > TimeSpan.FromSeconds(30));
        };
        DecorateNavigation();
        UpdateHeader();
        Navigation.SelectedIndex = 0;
    }

    private async void Window_Loaded(object sender, RoutedEventArgs e)
    {
        if (smoke) IsHitTestVisible = false;
        manager.Log("INFO", smoke ? "READ-ONLY SMOKE: all system mutations disabled." : "Application started");
        await InitializeStartupAsync();
        if (!startup.CanUseState) return;
        if (smoke && Environment.GetCommandLineArgs().Contains("--chrome-smoke")) await RunChromeSmokeAsync();
        else if (smoke && Environment.GetCommandLineArgs().Contains("--phase04-smoke")) await RunPhase04SmokeAsync();
        else if (themeSmoke) await RunThemeSmokeAsync();
        else if (smoke) await RunRenderSmokeAsync();
        else timer.Start();
    }

    private async Task<bool> RefreshAsync(bool heavy, bool operationRefresh = false)
    {
        if (renderingFixtures) { UpdateHeader(); return true; }
        await refreshGate.WaitAsync();
        try
        {
            if (executing && !operationRefresh || !startup.CanUseState) return true;
            snapshot = await manager.Probe.ReadAsync(heavy, snapshot);
            if (heavy) heavyAt = DateTime.UtcNow;
            LoadPreset();
            LogSnapshot(); UpdateHeader();
            // Timer polling must never destroy an uncommitted edit or a pending confirmation.
            if (page is "home" or "system" || heavy && page is "protection" or "maintenance" or "blocked" or "recent") { SaveDraft(); RenderPage(); }
            return snapshot.Error.Length == 0;
        }
        catch (Exception ex) { ReportException(L.Get("UI186"), ex); return false; }
        finally { refreshGate.Release(); }
    }

    private void LoadPreset()
    {
        try { preset = presetStore.Load(); trustedApply.Observe(preset); presetError = ""; }
        catch (Exception ex)
        {
            preset = [];
            presetError = L.Get("UI187") + ex.GetType().Name + L.Get("UI188");
            manager.ApplicationLog.Exception("Private preset load", ex);
        }
    }

    private void UpdateHeader()
    {
        UpdateCardAvailability();
        UpdateResponsiveLayout();
        StartupRing.SetActive(startup.IsBusy, preferences.ReducedMotion);
        StartupStep.Text = startup.Step;
        StartupStep.Visibility = startup.CanUseState ? Visibility.Collapsed : Visibility.Visible;
        if (!startup.CanUseState)
        {
            var temporary = new StatusText(startup.IsBusy ? L.Get("Starting") : startup.Badge, startup.IsBusy ? StatusTone.Warning : StatusTone.Error);
            SetStatus(HeaderService, temporary); HeaderVersion.Text = "—";
            SetStatus(HeaderPolicy, new("—", StatusTone.Neutral)); SetStatus(HeaderBadge, temporary);
            Footer.Text = startup.IsBusy ? L.Get("UI133") : L.Get("UI134");
            return;
        }
        SetStatus(HeaderService, HeaderPresentation.Service(snapshot));
        HeaderVersion.Text = HeaderPresentation.Version(snapshot);
        SetStatus(HeaderPolicy, HeaderPresentation.Policy(snapshot));
        SetStatus(HeaderBadge, StatusPresentation.Overall(snapshot));
        HeaderPolicy.Visibility = Visibility.Visible;
        DecorateNavigation();
        UpdateFooter();
    }

    private void LogSnapshot()
    {
        var raw = StatusPresentation.RawDiagnostics(snapshot);
        var key = string.Join("|", snapshot.Classification, snapshot.Service.State, snapshot.Version, raw);
        if (key == lastLoggedState) return;
        lastLoggedState = key;
        manager.Log("INFO", "Detected IPBan state: " + snapshot.Classification);
        manager.Log("INFO", "Service state: " + snapshot.Service.State);
        manager.Log("INFO", "Recovery classification: " + snapshot.Classification);
        manager.Log("INFO", logViewer.NativeStatus(snapshot.Classification != InstallationState.NOT_INSTALLED));
        manager.Log("INFO", raw);
        manager.Log("INFO", "IPBan informational version: " + snapshot.Version);
        foreach (var warning in new[] { snapshot.Error, snapshot.Firewall.Error, snapshot.Telemetry.Error }.Where(x => x.Length > 0))
            manager.Log("WARNING", "Diagnostics: " + warning);
    }

    private async void Navigation_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (PageHost == null || Navigation.SelectedItem is not ListBoxItem item) return;
        if (executing && (string)item.Tag != page)
        {
            Navigation.SelectedItem = Navigation.Items.Cast<ListBoxItem>().Single(x => (string)x.Tag == page);
            return;
        }
        SaveDraft();
        page = (string)item.Tag;
        Navigation.ScrollIntoView(item);
        int version = ++navigationVersion;
        actions.Navigate(page);
        // Each list owns its scrolling; the workspace itself is a bounded Grid.
        RenderPage();
        if (renderingFixtures || !IsLoaded || !startup.CanUseState) return;
        manager.Log("INFO", "GUI navigation: " + page);
        if (page is "maintenance" or "protection" or "whitelist" or "blocked" or "recent")
        {
            await RefreshAsync(true);
            if (version == navigationVersion && !executing)
            { SaveDraft(); RenderPage(); }
        }
    }

    private void Navigate(string destination)
    {
        bool historyChanged = showBlockHistory != (destination == "recent");
        bool samePage = page == PageMap.Canonical(destination);
        showBlockHistory = destination == "recent";
        destination = PageMap.Canonical(destination);
        Navigation.SelectedItem = Navigation.Items.Cast<ListBoxItem>().Single(x => (string)x.Tag == destination);
        if (samePage && historyChanged) { SaveDraft(); RenderPage(); }
    }
    private void SaveDraft()
    {
        if (input != null) drafts[page] = input.Text;
        if (whitelistTarget != null) targetIndex = whitelistTarget.SelectedIndex;
    }

    private string Unavailable(string action)
    {
        if (!startup.CanUseState) return L.Get("UI189");
        if (executing || actions.IsBusy) return L.Get("UI190");
        if (action is "add-preset" or "remove-preset" or "import-preset" or "export-preset")
            return presetError.Length > 0 ? presetError : "";
        if (action == "do-install") return InstallPresentation.Availability(snapshot).Reason;
        if (action is "repair" or "reinstall" or "force")
        {
            var option = RecoveryPresentation.Describe(snapshot).Options.Single(x => x.Action == action);
            return option.Enabled ? "" : option.Reason;
        }
        string blocked = RecoveryPresentation.BlockedReason(snapshot);
        if (blocked.Length > 0) return blocked;
        if (action == "do-remove") return snapshot.Classification == InstallationState.NOT_INSTALLED && !snapshot.Firewall.WhitelistRule && !snapshot.Firewall.BlockRule ? L.Get("UI019") : "";
        if (snapshot.Classification != InstallationState.HEALTHY) return L.Get("UI193");
        if (action == "apply-preset" && (presetError.Length > 0 || preset.Length == 0))
            return presetError.Length > 0 ? presetError : L.Get("UI194");
        if (action == "apply-preset" && !trustedApply.HasChanges(preset, snapshot.Whitelist))
            return L.Get("TrustedNoChanges");
        if (action is "do-service" or "do-restart" && snapshot.Service.State is not ("Running" or "Stopped"))
            return L.Get("UI195");
        if (action is "do-unban" or "unban-selected" && snapshot.Service.State != "Running")
            return L.Get("UI196");
        if (action == "do-update" && (available == null || Versions.Decision(snapshot.Version, available.Version) != "UPDATE AVAILABLE"))
            return L.Get("UI197");
        return "";
    }

    private async void Action_Click(object sender, RoutedEventArgs e)
    {
        if (!startup.CanUseState) return;
        if (executing || actions.IsBusy || sender is not Button { Tag: string action }) return;
        manager.Log("INFO", "Button operation: " + action); // Never log captured IP arguments.
        if (action.StartsWith("nav:", StringComparison.Ordinal)) { Navigate(action[4..]); return; }
        if (action == "native-log") { OpenIntegratedLog(LogSource.Native); return; }
        if (actions.Pending != null) { UpdateActionViews(); return; }
        if (action is "import-preset" or "export-preset")
        {
            string fileReason = Unavailable(action);
            if (fileReason.Length > 0) { Report(UiActionPhase.Warning, ActionTitle(action), fileReason, action); return; }
            await ExchangeTrustedFileAsync(action == "import-preset"); return;
        }
        if (action is "refresh" or "latest")
        {
            var request = new UiActionRequest(page, action, action == "latest" ? L.Get("UI198") : L.Get("UI199"));
            if (!actions.TryBegin(request)) return;
            await ExecuteRequestAsync(request); return;
        }
        // The visible target selector chooses exactly one source; changing it never edits the other.
        if (action is "add-white" or "remove-white" && targetIndex == 0)
            action = action == "add-white" ? "add-preset" : "remove-preset";
        string reason = Unavailable(action);
        if (reason.Length > 0) { Report(UiActionPhase.Warning, L.Get("UI200"), reason, action); return; }
        string address = action is "remove-white" or "remove-preset" or "unban-selected"
            ? (table?.SelectedItem as AddressRow)?.Address ?? "" : input?.Text.Trim() ?? "";
        if (action is "add-white" or "add-preset" or "do-unban" or "unban-selected" && !ConfigDocument.IsIPv4(address))
        { Report(UiActionPhase.Warning, L.Get("UI201"), L.Get("UI202"), action); return; }
        if (action is "remove-white" or "remove-preset" && address.Length == 0)
        { Report(UiActionPhase.Info, L.Get("UI203"), L.Get("UI204"), action); return; }
        if (action == "remove-preset" && !preset.Contains(address, StringComparer.OrdinalIgnoreCase) ||
            action == "remove-white" && !snapshot.Whitelist.Contains(address, StringComparer.OrdinalIgnoreCase))
        { Report(UiActionPhase.Info, L.Get("UI205"), L.Get("UI206"), action); return; }
        var requestToConfirm = new UiActionRequest(page, action, ActionTitle(action),
            action == "apply-preset" ? JsonSerializer.Serialize(preset.ToArray()) :
            action == "do-update" ? JsonSerializer.Serialize(available) : address,
            action == "do-service" ? snapshot.Service.State != "Running" : null);
        if (!UiActionState.RequiresConfirmation(action))
        {
            if (!actions.TryBegin(requestToConfirm)) return;
            await ExecuteRequestAsync(requestToConfirm, revalidate: action is not ("add-preset" or "remove-preset")); return;
        }
        string question = action switch
        {
            "do-remove" => L.Get("state.remove.confirm"),
            "force" => L.Get("UI219"),
            _ => L.Get("UI220")
        };
        actions.RequestConfirmation(requestToConfirm, question, danger: true);
        SaveDraft(); RenderPage();
    }

    private async Task ConfirmAsync(Guid token)
    {
        if (!actions.TryConfirm(token, page, out var request) || request == null) return;
        manager.Log("INFO", "Confirmed operation: " + request.Action);
        // Busy starts atomically before awaiting the probe, blocking double clicks and changed input.
        await ExecuteRequestAsync(request, revalidate: true);
    }

    private async Task ExecuteRequestAsync(UiActionRequest request, bool revalidate = false)
    {
        if (!startup.CanUseState) return;
        Interlocked.Increment(ref operationEpoch);
        executing = true;
        SaveDraft(); operationSteps.Clear();
        SetOperationInteraction(true); RenderPage(); UpdateActionViews();
        try
        {
            if (smoke && operationFrameProbe != null) await operationFrameProbe();
            bool query = request.Action is "refresh" or "latest";
            if (smoke && !query)
            {
                manager.Log("WARNING", "Operation result: " + request.Action + " blocked by read-only mode.");
                actions.Complete(UiActionPhase.Warning, L.Get("UI221"));
                return;
            }
            if (revalidate && request.Action != "remove-preset")
            {
                if (!await RefreshAsync(true, true))
                { manager.Log("ERROR", "Operation result: live revalidation failed; no mutation."); actions.Complete(UiActionPhase.Error, L.Get("UI222")); return; }
                // Availability must be rechecked without letting the UI busy guard mask real reasons.
                string reason = ActionTimeReason(request);
                if (reason.Length > 0) { manager.Log("WARNING", "Operation result: " + request.Action + " cancelled: " + reason); actions.Complete(UiActionPhase.Warning, reason); return; }
            }
            OperationResult result;
            switch (request.Action)
            {
                case "refresh":
                    bool ok = await RefreshAsync(true, true);
                    result = new(ok, ok ? L.Get("UI223") : L.Get("UI224"));
                    break;
                case "latest":
                    actions.Progress(L.Get("UI225")); UpdateActionViews();
                    available = smoke ? new("4.1.0", DateTimeOffset.UtcNow) : await manager.LatestAsync();
                    result = new(true, UpdateMessage()); break;
                case "add-preset":
                    bool added = await Task.Run(() => presetStore.Add(request.Argument));
                    result = new(true, added ? L.Get("UI226") : L.Get("UI227")); break;
                case "remove-preset":
                    bool removed = await Task.Run(() => presetStore.Remove(request.Argument));
                    result = new(true, removed ? L.Get("UI228") : L.Get("UI229")); break;
                default:
                    result = await manager.ExecuteAsync(() => request.Action switch
                    {
                        "do-install" => manager.InstallAsync(),
                        "do-profile" => manager.ProfileAsync(),
                        "add-white" => manager.WhitelistAsync(request.Argument, false),
                        "remove-white" => manager.WhitelistAsync(request.Argument, true),
                        "apply-preset" => manager.ApplyTrustedPresetAsync(JsonSerializer.Deserialize<string[]>(request.Argument) ?? []),
                        "do-unban" or "unban-selected" => manager.UnbanAsync(request.Argument),
                        "do-update" => manager.UpdateAsync(JsonSerializer.Deserialize<ReleaseInfo>(request.Argument) ?? throw new InvalidOperationException("Missing approved release.")),
                        "do-service" => manager.ToggleServiceAsync(request.StartService ?? throw new InvalidOperationException("Missing service intent.")),
                        "do-restart" => manager.RestartAsync(),
                        "do-remove" => manager.RemoveAsync(true),
                        "repair" => manager.RecoveryAsync(RecoveryMode.Repair, true),
                        "reinstall" => manager.RecoveryAsync(RecoveryMode.ReinstallOver, true),
                        "force" => manager.RecoveryAsync(RecoveryMode.ForceReinstall, true),
                        _ => Task.FromResult(new OperationResult(false, L.Get("UI230")))
                    });
                    break;
            }
            string message = request.Action == "apply-preset" && result.Success ? L.Get("WhitelistApplied") :
                request.Action is "repair" or "reinstall" or "force" && result.Success ? RecoveryPresentation.SuccessMessage(request.Action) :
                request.Action == "do-profile" && result.Success ? L.Get("UI231") :
                request.Action == "do-service" && result.Success ? request.StartService == true ? L.Get("UI232") : L.Get("UI233") :
                L.Message(StatusPresentation.UserMessage(result.Message));
            if (result.RetainedDirectory != null) message += L.Get("UI234") + result.RetainedDirectory;
            if (request.Action == "do-profile" && result.Success)
            { operationSteps.Add("✓ Firewall"); operationSteps.Add("✓ Whitelist"); }
            actions.Complete(result.Success ? UiActionPhase.Success : UiActionPhase.Error, message);
            if (result.Success && request.Action == "apply-preset") trustedApply.Applied();
            manager.Log(result.Success ? "PASS" : "ERROR", "Operation result: " + request.Action + " · " + message);
            if (result.Success && request.Action is "add-white" or "add-preset" or "do-unban") drafts[request.Page] = "";
        }
        catch (Exception ex)
        {
            manager.ApplicationLog.Exception("GUI operation " + request.Action, ex);
            actions.Complete(UiActionPhase.Error, L.Get("UI235") + ex.GetType().Name + L.Get("UI236"));
        }
        finally
        {
            try { if (!renderingFixtures) await RefreshAsync(true, true); }
            finally { executing = false; SetOperationInteraction(false); }
            RenderPage(); UpdateActionViews();
        }
    }

    private string ActionTimeReason(UiActionRequest request)
    {
        string blocked = RecoveryPresentation.BlockedReason(snapshot);
        if (blocked.Length > 0) return blocked;
        if (request.Action == "do-remove") return snapshot.Classification == InstallationState.NOT_INSTALLED && !snapshot.Firewall.WhitelistRule && !snapshot.Firewall.BlockRule ? L.Get("UI019") : "";
        if (request.Action is "repair" or "reinstall" or "force")
        {
            var option = RecoveryPresentation.Describe(snapshot).Options.Single(x => x.Action == request.Action);
            return option.Enabled ? "" : option.Reason;
        }
        if (request.Action == "do-install")
            return snapshot.Classification == InstallationState.NOT_INSTALLED ? "" : L.Get("UI237");
        if (snapshot.Classification != InstallationState.HEALTHY) return L.Get("UI238");
        if (request.Action == "do-service" &&
            (request.StartService == true ? snapshot.Service.State != "Stopped" : snapshot.Service.State != "Running"))
            return L.Get("UI239");
        if (request.Action is "do-unban" or "unban-selected" && snapshot.Service.State != "Running")
            return L.Get("UI240");
        if (request.Action == "do-update")
        {
            var approved = JsonSerializer.Deserialize<ReleaseInfo>(request.Argument);
            if (approved == null || Versions.Decision(snapshot.Version, approved.Version) != "UPDATE AVAILABLE")
                return L.Get("UI241");
        }
        return "";
    }

    private void UpdateActionViews()
    {
        UpdateCardAvailability();
        UpdateOperationalLayout();
        if (!startup.CanUseState)
        {
            CurrentOperation.Show(new(startup.IsBusy ? UiActionPhase.Working : UiActionPhase.Error,
                L.Get("UI159"), startup.Step), startup.IsBusy ? "#EABA60" : "#D77780");
            return;
        }
        OperationSurface.SetActive(actions.IsBusy, preferences.ReducedMotion);
        UpdateFooter();
        CurrentOperation.Show(actions.Current);
        if (pageStatus != null) pageStatus.Compact = actions.ForPage(page).Phase != UiActionPhase.Error;
        pageStatus?.Show(actions.Pending is { } waiting && waiting.Request.Page == page
            ? actions.ForPage(page) with { Message = L.Get("UI242") } : actions.ForPage(page));
        if (pageStatus != null) pageStatus.Visibility = actions.Pending != null || actions.ForPage(page).Phase is UiActionPhase.Idle or UiActionPhase.Working ? Visibility.Collapsed : Visibility.Visible;
        if (confirmationHost == null) return;
        confirmationHost.Children.Clear();
        if (actions.Pending is not { } pending || pending.Request.Page != page) return;
        var content = new StackPanel();
        content.Children.Add(Text(pending.Message, 13, pending.Danger ? "#EABA60" : "#D5E8EB"));
        var row = new WrapPanel();
        var confirm = new Button { Content = pending.Danger ? L.Get("UI243") : L.Get("UI244"), Style = (Style)FindResource(pending.Danger ? "Danger" : "Primary"), Margin = new(0, 8, 8, 0) };
        if (pending.Request.Action == "do-remove") confirm.Content = L.Get("RemoveConfirmButton");
        confirm.Click += async (_, _) => await ConfirmAsync(pending.Token);
        var cancel = new Button { Content = L.Get("UI245"), Margin = new(0, 8, 0, 0) };
        cancel.Click += (_, _) => { actions.CancelConfirmation(); manager.Log("INFO", "Operation cancelled."); RenderPage(); };
        row.Children.Add(confirm); row.Children.Add(cancel); content.Children.Add(row);
        confirmationHost.Children.Add(new Border { Child = content, BorderBrush = Brush(pending.Danger ? "#A86749" : "#32616B"), BorderThickness = new(1), CornerRadius = new(4), Padding = new(12), Margin = new(0, 8, 0, 8) });
        confirmationHost.BringIntoView();
    }

    private void SetOperationInteraction(bool blocked)
    {
        bool hadNavigationFocus = Navigation.IsKeyboardFocusWithin;
        NavigationInputGate.Apply(Navigation, blocked);
        if (blocked && hadNavigationFocus)
        {
            CurrentOperation.Focusable = true;
            CurrentOperation.Focus();
        }
    }

    private void Report(UiActionPhase phase, string title, string message, string action = "")
    {
        actions.Report(phase, title, message, page, action);
        manager.Log(phase == UiActionPhase.Error ? "ERROR" : phase == UiActionPhase.Warning ? "WARNING" : "INFO", title + ": " + message);
        UpdateActionViews();
    }
    internal void ReportException(string title, Exception ex)
    {
        manager.ApplicationLog.Exception(title, ex);
        string message = L.Get("UI246") + ex.GetType().Name + L.Get("UI236");
        if (executing) actions.Progress(message);
        else if (actions.IsBusy) actions.Complete(UiActionPhase.Error, message);
        else { actions.CancelConfirmation(); actions.Report(UiActionPhase.Error, title, message, page); }
        UpdateActionViews();
    }
    private void ShowLogResult(LogOpenResult result)
    {
        Report(result.Success ? UiActionPhase.Success : result.Unavailable ? UiActionPhase.Info : UiActionPhase.Error,
            L.Get("UI069"), result.Message, "open-log");
    }
    private void OpenLog_Click(object sender, RoutedEventArgs e) => OpenIntegratedLog(LogSource.Application);
    private void OpenLogsFolder_Click(object sender, RoutedEventArgs e) => ShowLogResult(logViewer.OpenLogsFolder());
    private void Minimize_Click(object sender, RoutedEventArgs e) => SystemCommands.MinimizeWindow(this);
    private void Maximize_Click(object sender, RoutedEventArgs e)
    {
        if (WindowState == WindowState.Maximized) SystemCommands.RestoreWindow(this);
        else SystemCommands.MaximizeWindow(this);
    }
    private void Close_Click(object sender, RoutedEventArgs e) => SystemCommands.CloseWindow(this);
    private void Window_StateChanged(object? sender, EventArgs e)
    {
        if (MaximizeButton == null) return;
        MaximizeButton.Content = WindowState == WindowState.Maximized ? "❐" : "□";
        MaximizeButton.SetResourceReference(ToolTipProperty, WindowState == WindowState.Maximized ? "loc.RestoreWindow" : "loc.Maximize");
    }
    private void Window_Closing(object? sender, CancelEventArgs e)
    {
        if (executing || actions.IsBusy)
        {
            e.Cancel = true; manager.Log("WARNING", "Close blocked: operation in progress.");
            actions.Progress(L.Get("UI247")); UpdateActionViews();
        }
        else
        {
            if (!smoke)
                try { WindowPlacementStore.Save(WindowPlacementPath, WindowPlacementStore.Capture(new System.Windows.Interop.WindowInteropHelper(this).Handle)); }
                catch (Exception ex) { manager.ApplicationLog.Exception("Save window placement", ex); }
            timer.Stop(); manager.Log("INFO", "GUI closing");
        }
    }
    private static string StepLabel(string message) => message.Contains("backup verified", StringComparison.Ordinal) ? L.Get("UI248") :
        message.Contains("written config", StringComparison.Ordinal) ? L.Get("UI249") :
        message.Contains("service Stopped", StringComparison.Ordinal) ? L.Get("UI250") :
        message.Contains("service Running", StringComparison.Ordinal) ? L.Get("UI251") :
        message.Contains("stop service", StringComparison.Ordinal) ? L.Get("UI252") :
        message.Contains("start service", StringComparison.Ordinal) ? L.Get("UI253") : StatusPresentation.UserMessage(message);
    private static string ActionTitle(string action) => action switch
    {
        "do-remove" => L.Get("state.remove"), "do-restart" => L.Get("state.restart"),
        "do-install" => L.Get("UI254"), "do-profile" => L.Get("UI255"), "do-service" => L.Get("UI256"),
        "add-white" or "add-preset" => L.Get("UI257"), "remove-white" or "remove-preset" => L.Get("UI258"),
        "apply-preset" => L.Get("UI259"), "do-unban" or "unban-selected" => L.Get("UI260"),
        "import-preset" => L.Get("TrustedLoad"), "export-preset" => L.Get("TrustedSave"),
        "do-update" => L.Get("UI261"), "force" => "Force Reinstall", "repair" => "Repair", "reinstall" => "Reinstall over", _ => action
    };
}
