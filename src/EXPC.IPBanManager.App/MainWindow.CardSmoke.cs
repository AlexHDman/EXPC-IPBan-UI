using EXPC.IPBanManager.Core;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;

namespace EXPC.IPBanManager.App;

public partial class MainWindow
{
    private async Task<object[]> VerifyGlobalCardAsync(Action<string, FrameworkElement, double> capture)
    {
        if (!smoke || !renderingFixtures) throw new InvalidOperationException("Synthetic Card verification only.");
        var checks = new List<object>(); var dpi = VisualTreeHelper.GetDpi(this);
        try
        {
            foreach (var language in new[] { "ru", "en" })
            foreach (double scale in new[] { 1d, 1.25, 1.5, 2d })
            foreach (bool maximized in new[] { true, false })
            foreach (bool attention in new[] { false, true })
            {
                preferences = new(language, true); ApplyPreferences(); actions.Report(UiActionPhase.Idle, "", "", "home");
                WindowState = maximized ? WindowState.Maximized : WindowState.Normal;
                if (!maximized) { Width = 1920 / scale; Height = 1080 / scale; }
                VisualTreeHelper.SetRootDpi(this, new DpiScale(scale, scale));
                snapshot = HealthyFixture(); if (attention) snapshot = snapshot with { Firewall = snapshot.Firewall with { Readable = false } };
                foreach (string target in PageMap.Pages)
                {
                    UpdateHeader(); Navigate(target); RenderPage(); UpdateLayout();
                    await Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
                    var buttons = Descendants<Button>(this).Where(x => x.Tag as string == "export-protection-card").ToArray();
                    if (buttons.Length != 1 || buttons[0] != HeaderCard || Descendants<Button>(PageHost).Contains(HeaderCard) ||
                        HeaderCard.Content as string != (language == "ru" ? "Карточка" : "Card"))
                        throw new InvalidOperationException("Card must exist once, in the header only, with the correct locale.");
                    Rect Bounds(FrameworkElement e) => e.TransformToAncestor(HeaderSurface).TransformBounds(new Rect(e.RenderSize));
                    var bounds = Bounds(HeaderCard); var summary = Bounds(HeaderSummary);
                    if (!HeaderCard.IsVisible || !HeaderCard.IsEnabled || bounds.Left < 0 || bounds.Top < 0 ||
                        bounds.Right > HeaderSurface.ActualWidth || bounds.Bottom > HeaderSurface.ActualHeight ||
                        Math.Abs(summary.Left - bounds.Right - 12) > 1 ||
                        new[] { ProductTitle, HeaderTagline, ApplicationVersion, HeaderBadge, HeaderPolicy }.Any(e => bounds.IntersectsWith(Bounds(e))))
                        throw new InvalidOperationException("Global Card clipped, overlaps, or is not immediately left of IPBan.");
                    if (!System.Windows.Shell.WindowChrome.GetIsHitTestVisibleInChrome(HeaderCard))
                        throw new InvalidOperationException("Card must remain interactive inside custom chrome.");
                    var before = actions.Current; HeaderCard.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    if (actions.Current != before) throw new InvalidOperationException("Card smoke bypassed readonly guard.");
                    if (target == "home" && language == "ru" && scale == 1)
                        capture("card-header-" + (maximized ? "max" : "restored") + (attention ? "-attention" : "-healthy"), this, scale);
                    checks.Add(new { Check = "One global Card, immediately left of IPBan, available on every page", language, scale, maximized, attention, target });
                }
            }
            foreach (string language in new[] { "ru", "en" })
            {
                preferences = new(language, true); ApplyPreferences();
                startup.Begin(); UpdateHeader(); Disabled("CardUnavailableState");
                startup.Complete(false); UpdateHeader(); Disabled("CardUnavailableState");
                startup.Begin(); startup.Complete(true); actions.Report(UiActionPhase.Idle, "", "", "home");
                actions.TryBegin(new("home", "card-fixture", "Synthetic")); UpdateActionViews(); Disabled("CardUnavailableBusy");
                actions.Complete(UiActionPhase.Success, ""); executing = true; UpdateActionViews(); Disabled("CardUnavailableBusy"); executing = false;
                actions.RequestConfirmation(new("home", "force", "Synthetic"), "Synthetic only"); UpdateActionViews(); Disabled("CardUnavailableConfirmation");
                actions.CancelConfirmation(); UpdateActionViews();
                if (!HeaderCard.IsEnabled) throw new InvalidOperationException("Card did not re-enable after unavailable state cleared.");
                checks.Add(new { Check = "Card immediately disables/re-enables for startup error, busy, executing, confirmation with localized reasons", language });
            }
        }
        finally
        {
            executing = false; actions.CancelConfirmation(); startup.Begin(); startup.Complete(true);
            WindowState = WindowState.Normal; VisualTreeHelper.SetRootDpi(this, dpi); snapshot = HealthyFixture(); preferences = new("ru", true); ApplyPreferences(); UpdateCardAvailability();
        }
        return checks.ToArray();
        void Disabled(string key)
        {
            if (HeaderCard.IsEnabled || HeaderCard.ToolTip as string != L.Get(key) || !ToolTipService.GetShowOnDisabled(HeaderCard))
                throw new InvalidOperationException("Disabled Card requires a visible localized reason: " + key);
        }
    }
}
