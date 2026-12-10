using System.Windows;
using System.Security.Principal;
using EXPC.IPBanManager.Infrastructure.Windows;

namespace EXPC.IPBanManager.App;

public partial class App : Application
{
    internal static string ExecutableHash()
    {
        using var stream = System.IO.File.OpenRead(Environment.ProcessPath!);
        return Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(stream));
    }
    internal static string VerificationDirectory
    {
        get
        {
            string? requested = Environment.GetCommandLineArgs().FirstOrDefault(x => x.StartsWith("--verification-root=", StringComparison.Ordinal));
            if (requested != null)
            {
                string verified = System.IO.Path.GetFullPath(requested["--verification-root=".Length..]);
                if (!verified.StartsWith(@"C:\AI\EXPC-IPBan\artifacts\verification\", StringComparison.OrdinalIgnoreCase))
                    throw new InvalidOperationException("Verification output must be inside the canonical project staging area.");
                Paths.AssertOrdinaryDirectory(verified);
                return verified;
            }
            var baseDirectory = new System.IO.DirectoryInfo(AppContext.BaseDirectory);
            return System.IO.Path.GetFullPath(System.IO.Path.Combine(AppContext.BaseDirectory,
                baseDirectory.Parent?.Name.Equals("dist", StringComparison.OrdinalIgnoreCase) == true
                    ? "..\\..\\artifacts\\verification" : "..\\verification"));
        }
    }
    private Mutex? instance;
    private ActivationRelay? activation;
    private ApplicationLog log = new();
    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        bool themeSmoke = e.Args.Contains("--theme-smoke");
        bool smoke = themeSmoke || e.Args.Contains("--smoke-readonly") || e.Args.Contains("--phase04-smoke") || e.Args.Contains("--chrome-smoke");
        if (smoke) log = new(System.IO.Path.Combine(VerificationDirectory, "logs"));
        try { L.SetLanguage(smoke ? "ru" : UserPreferences.Load(UserPreferences.DefaultPath).Language); }
        catch { L.SetLanguage(UserPreferences.Default.Language); }
        log.MessageFormatter = L.Message;
        try
        {
            using var identity = WindowsIdentity.GetCurrent();
            log.StartSession(typeof(App).Assembly.GetName().Version?.ToString(3) ?? "unknown", new WindowsPrincipal(identity).IsInRole(WindowsBuiltInRole.Administrator));
        }
        catch (Exception ex)
        {
            MessageBox.Show(L.Get("UI051") + log.FilePath + "\n" + ex.GetType().Name, "ERROR • Application log", MessageBoxButton.OK, MessageBoxImage.Error);
            Shutdown(-1); return;
        }
        instance = new Mutex(true, @"Global\EXPC.IPBanManager.GUI", out bool created);
        if (!created) { _ = ActivationRelay.ActivateExisting(); log.Write("WARNING", "Application already running; duplicate launch stopped."); Shutdown(); return; }
        DispatcherUnhandledException += (_, args) =>
        {
            log.Exception("Unhandled GUI exception", args.Exception);
            if (MainWindow is MainWindow main) main.ReportException(L.Get("UI270"), args.Exception);
            args.Handled = true;
        };
        AppDomain.CurrentDomain.UnhandledException += (_, args) => { if (args.ExceptionObject is Exception ex) log.Exception("Unhandled application exception", ex); };
        TaskScheduler.UnobservedTaskException += (_, args) => log.Exception("Unobserved task exception", args.Exception);
        var window = new MainWindow(smoke, log, e.Args.Contains("--exit-after-smoke"), themeSmoke); MainWindow = window; window.Show();
        activation = new(() => Dispatcher.InvokeAsync(() => { if (window.WindowState == WindowState.Minimized) window.WindowState = WindowState.Normal; window.Show(); window.Activate(); log.Write("INFO", "Existing Manager window activated."); }));
    }
    protected override void OnExit(ExitEventArgs e) { activation?.Dispose(); log.Write("INFO", "Application stopped; exit code: " + e.ApplicationExitCode); instance?.Dispose(); base.OnExit(e); }
}
