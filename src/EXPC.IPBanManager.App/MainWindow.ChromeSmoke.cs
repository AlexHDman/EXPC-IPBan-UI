using System.IO;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Threading;

namespace EXPC.IPBanManager.App;

public partial class MainWindow
{
    // Tests only our own HWND. No mouse injection, external windows or IPBan mutations.
    private async Task RunChromeSmokeAsync()
    {
        var checks = new List<string>();
        string directory = Path.Combine(App.VerificationDirectory, "chrome");
        Directory.CreateDirectory(directory);
        try
        {
            nint handle = new WindowInteropHelper(this).Handle;
            Require(WindowState == WindowState.Maximized, "default startup is Maximized regardless of old restored size");
            if (Environment.GetCommandLineArgs().Contains("--verify-placement-relaunch"))
            {
                var saved = WindowPlacementStore.Load(WindowPlacementPath);
                Require(saved != null && saved with { Maximized = true } == WindowPlacementStore.Capture(handle), "startup placement restored across processes");
                Require(WindowState == WindowState.Maximized, "startup restored maximized state");
            }
            renderingFixtures = true; snapshot = HealthyFixture(); UpdateHeader(); RenderPage();
            WindowState = WindowState.Normal; Width = 1200; Height = 800;
            await Idle();
            var original = new Rect(Left, Top, ActualWidth, ActualHeight);
            IsHitTestVisible = true;
            try
            {
                Require(ChromeGetWindowRect(handle, out var r), "native window bounds");
                int middleX = (r.Left + r.Right) / 2, middleY = (r.Top + r.Bottom) / 2;
                (int x, int y, int hit, string name)[] edges =
                [ (r.Left + 2, middleY, 10, "left"), (r.Right - 3, middleY, 11, "right"),
                  (middleX, r.Top + 2, 12, "top"), (middleX, r.Bottom - 3, 15, "bottom"),
                  (r.Left + 2, r.Top + 2, 13, "top-left"), (r.Right - 3, r.Top + 2, 14, "top-right"),
                  (r.Left + 2, r.Bottom - 3, 16, "bottom-left"), (r.Right - 3, r.Bottom - 3, 17, "bottom-right") ];
                foreach (var edge in edges) Require(Hit(edge.x, edge.y) == edge.hit, "native resize " + edge.name);
                foreach (FrameworkElement element in new FrameworkElement[] { HeaderLogo, ApplicationVersion, HeaderSummary })
                {
                    Point p = element.PointToScreen(new Point(element.ActualWidth / 2, element.ActualHeight / 2));
                    Require(Hit((int)p.X, (int)p.Y) == 2, "native caption drag " + element.Name);
                }
                Point badgePoint = HeaderBadge.PointToScreen(new Point(HeaderBadge.ActualWidth / 2, HeaderBadge.ActualHeight / 2));
                Require(Hit((int)badgePoint.X, (int)badgePoint.Y) == 1, "interactive Attention badge routing");
                foreach (var button in new[] { MinimizeButton, MaximizeButton, CloseButton, HeaderCard })
                {
                    Point p = button.PointToScreen(new Point(button.ActualWidth / 2, button.ActualHeight / 2));
                    Require(Hit((int)p.X, (int)p.Y) == 1, "interactive caption " + button.Name);
                }
            }
            finally { IsHitTestVisible = false; }
            MaximizeButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); await Idle();
            Require(WindowState == WindowState.Maximized, "maximize button");
            Require(MaximizeButton.Content?.ToString() == "❐", "restore glyph");
            MaximizeButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); await Idle();
            Require(WindowState == WindowState.Normal && Near(original, new Rect(Left, Top, ActualWidth, ActualHeight)), "restore original bounds");
            MinimizeButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); await Idle();
            Require(WindowState == WindowState.Minimized, "minimize button");
            SystemCommands.RestoreWindow(this); await Idle();
            Require(WindowState == WindowState.Normal, "restore from taskbar/minimized");
            Width = 200; Height = 200; await Idle();
            Require(ActualWidth >= MinWidth && ActualHeight >= MinHeight, "minimum window size enforced");
            Width = original.Width; Height = original.Height; await Idle();
            Left += 24; Top += 18; Width += 32; Height += 24; await Idle();
            Require(Math.Abs(Left - original.Left - 24) < 2 && Math.Abs(ActualWidth - original.Width - 32) < 2, "move and resize normal window");
            Require(HeaderService.Text == L.Get("HeaderRunning") && HeaderPolicy.Text == L.Get("HeaderPolicyActive"), "balanced healthy header");
            Require(HeaderVersion.Text == "v4.1.0" && ApplicationVersion.Text == "v" + typeof(App).Assembly.GetName().Version!.ToString(3), "separate product versions");
            var normalPlacement = WindowPlacementStore.Capture(handle);
            WindowPlacementStore.Save(WindowPlacementPath, normalPlacement);
            Left += 30; Top += 20; Width += 50; await Idle();
            WindowPlacementStore.Apply(handle, WindowPlacementStore.Load(WindowPlacementPath)!); await Idle();
            Require(WindowPlacementStore.Capture(handle) == normalPlacement, "saved normal position and size restored");
            // Simulate a removed monitor without altering any display settings.
            WindowPlacementStore.Apply(handle, normalPlacement with { Left = 70000, Top = 70000, Right = 71200, Bottom = 70800 }); await Idle();
            var relocated = WindowPlacementStore.Capture(handle);
            Require(relocated.Left != 70000 && relocated.Top != 70000, "off-screen placement relocated by Windows");
            WindowPlacementStore.Apply(handle, normalPlacement); await Idle();
            SystemCommands.MaximizeWindow(this); await Idle();
            WindowPlacementStore.Save(WindowPlacementPath, WindowPlacementStore.Capture(handle));
            Require(WindowPlacementStore.Load(WindowPlacementPath) is { Maximized: true }, "maximized placement saved for next launch");
            Closed += (_, _) =>
            {
                checks.Add("close button");
                Write("PASS", null);
            };
            if (exitAfterSmoke) CloseButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            else Write("PASS", null);

            int Hit(int x, int y) => (int)ChromeSendMessage(handle, 0x0084, 0, (nint)((y << 16) | (x & 0xffff)));
        }
        catch (Exception ex)
        {
            Write("FAIL", ex.Message);
            if (exitAfterSmoke) Close();
        }
        void Require(bool value, string name) { if (!value) throw new InvalidOperationException(name); checks.Add(name); }
        void Write(string result, string? error) => File.WriteAllText(Path.Combine(directory, "verification.json"), JsonSerializer.Serialize(new
        { Result = result, SourceSHA256 = App.ExecutableHash(), Checks = checks, Error = error,
          Method = "Own HWND native hit-testing + actual WPF caption buttons/state transitions; physical mouse gestures not tested", ReadOnly = true }, new JsonSerializerOptions { WriteIndented = true }));
        static async Task Idle() => await System.Windows.Threading.Dispatcher.CurrentDispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
        static bool Near(Rect a, Rect b) => Math.Abs(a.X - b.X) < 2 && Math.Abs(a.Y - b.Y) < 2 && Math.Abs(a.Width - b.Width) < 2 && Math.Abs(a.Height - b.Height) < 2;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct ChromeRect { public int Left, Top, Right, Bottom; }
    [DllImport("user32.dll", EntryPoint = "GetWindowRect")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool ChromeGetWindowRect(nint window, out ChromeRect rect);
    [DllImport("user32.dll", EntryPoint = "SendMessageW")]
    private static extern nint ChromeSendMessage(nint window, uint message, nint wParam, nint lParam);
}
