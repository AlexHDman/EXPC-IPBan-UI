using System.Security.Cryptography;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace EXPC.IPBanManager.App;

public partial class MainWindow
{
    private void CheckBrandingIdentity()
    {
        foreach (var item in new[] {
            (HeaderLogo, "logo_Header_left.png", 1254, 1254, "E75D2FFB562E4BA33C57AE48659452D85155C0D26584C8DD2DCE5279CC763742"),
            (SidebarLogo, "logo_Footer_left_ui.png", 2030, 775, "5144F83A27D0104BF0FD9F6EDA4B311A74735C203E39BA06C39118A5D099B0B8") })
        {
            if (item.Item1.Source is not BitmapSource bitmap || bitmap.PixelWidth != item.Item3 || bitmap.PixelHeight != item.Item4 || item.Item1.Stretch != Stretch.Uniform)
                throw new InvalidOperationException("Wrong approved branding asset: " + item.Item2);
            using var stream = Application.GetResourceStream(new Uri("Brand/" + item.Item2, UriKind.Relative)).Stream;
            if (Convert.ToHexString(SHA256.HashData(stream)) != item.Item5) throw new InvalidOperationException("Embedded branding bytes changed.");
        }
    }

    private async Task<object[]> VerifyBrandingAsync(Action<string, FrameworkElement, double> capture)
    {
        if (!smoke || !renderingFixtures) throw new InvalidOperationException("Synthetic branding verification only.");
        var checks = new List<object>(); var dpi = VisualTreeHelper.GetDpi(this);
        CheckBrandingIdentity();
        try
        {
            foreach (double scale in new[] { 1d, 1.25, 1.5, 2d })
            foreach (bool maximized in new[] { true, false })
            {
                WindowState = maximized ? WindowState.Maximized : WindowState.Normal;
                if (!maximized) { Width = 1920 / scale; Height = 1080 / scale; }
                VisualTreeHelper.SetRootDpi(this, new DpiScale(scale, scale));
                snapshot = HealthyFixture(); UpdateHeader(); Navigate("home"); RenderPage(); UpdateLayout();
                await Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
                CheckBrandingGeometry();
                foreach (var phase in new[] { UiActionPhase.Idle, UiActionPhase.Success, UiActionPhase.Warning, UiActionPhase.Error })
                {
                    actions.Report(phase, "", "", "home"); UpdateFooter(); UpdateLayout();
                    string expected = L.Get(phase == UiActionPhase.Error ? "UI134" : phase == UiActionPhase.Warning ? "UI135" : "UI136");
                    if (Footer.Text != expected) throw new InvalidOperationException("Footer status stopped reflecting the operation state.");
                    CheckBrandingGeometry();
                }
                actions.Report(UiActionPhase.Idle, "", "", "home");
                if (!actions.TryBegin(new("home", "footer-fixture", "Synthetic status only"))) throw new InvalidOperationException("Footer busy fixture failed.");
                UpdateFooter(); UpdateLayout();
                if (Footer.Text != L.Get("UI133")) throw new InvalidOperationException("Footer busy indicator missing.");
                CheckBrandingGeometry();
                actions.Complete(UiActionPhase.Success, ""); UpdateFooter(); UpdateLayout();
                capture("branding-" + scale.ToString(System.Globalization.CultureInfo.InvariantCulture) + (maximized ? "-max" : "-desktop"), this, scale);
                checks.Add(new { Check = "Exact embedded branding, aspect ratio, bounds and separation", scale, maximized,
                    HeaderWidth = HeaderLogo.ActualWidth, HeaderHeight = HeaderLogo.ActualHeight,
                    FooterWidth = SidebarLogo.ActualWidth, FooterHeight = SidebarLogo.ActualHeight });
            }
        }
        finally { WindowState = WindowState.Normal; VisualTreeHelper.SetRootDpi(this, dpi); }
        return checks.ToArray();
    }

    private void CheckBrandingGeometry()
    {
        foreach (var item in new[] { (HeaderLogo, HeaderSurface), (SidebarLogo, FooterSurface) })
        {
            var logo = item.Item1; var image = (BitmapSource)logo.Source;
            if (Math.Abs(logo.ActualWidth / logo.ActualHeight - (double)image.PixelWidth / image.PixelHeight) > .001)
                throw new InvalidOperationException("Branding aspect ratio changed.");
            var rect = logo.TransformToAncestor(item.Item2).TransformBounds(new Rect(logo.RenderSize));
            if (rect.X < 0 || rect.Y < 0 || rect.Right > item.Item2.ActualWidth + 1 || rect.Bottom > item.Item2.ActualHeight + 1)
                throw new InvalidOperationException("Branding clipped by surface.");
            // Render on the actual theme brush; transparent PNG edges must exactly match it.
            var visual = new DrawingVisual();
            var surface = item.Item2.Background ?? (SolidColorBrush)FindResource("Bg");
            using (var context = visual.RenderOpen()) { context.DrawRectangle(surface, null, new Rect(0, 0, 100, 100)); context.DrawImage(image, new Rect(0, 0, 100, 100)); }
            var bitmap = new RenderTargetBitmap(100, 100, 96, 96, PixelFormats.Pbgra32); bitmap.Render(visual);
            var pixels = new byte[40000]; bitmap.CopyPixels(pixels, 400, 0);
            var color = ((SolidColorBrush)surface).Color;
            foreach (int offset in new[] { 0, 396, 39600, 39996 })
                if (pixels[offset] != color.B || pixels[offset+1] != color.G || pixels[offset+2] != color.R)
                    throw new InvalidOperationException("Visible rectangular branding matte.");
        }
        Rect Bounds(FrameworkElement e) => e.TransformToAncestor(this).TransformBounds(new Rect(e.RenderSize));
        if (new[] { ProductTitle, HeaderTagline, ApplicationVersion }.Any(e => Bounds(HeaderLogo).IntersectsWith(Bounds(e))) ||
            Bounds(SidebarLogo).IntersectsWith(Bounds(NavigationSurface)))
            throw new InvalidOperationException("Branding overlaps adjacent UI.");
        // The approved footer bitmap has transparent lower padding; the status uses that free space.
        var logoBounds = Bounds(SidebarLogo);
        var artworkBottom = logoBounds.Top + logoBounds.Height * 692 / 775;
        var footerBounds = Bounds(Footer); var sloganBounds = Bounds(FooterSlogan);
        var surfaceBounds = Bounds(FooterSurface);
        if (FooterSlogan.FontSize != 22 || FooterSlogan.FontWeight != FontWeights.Light || FooterSlogan.Effect != null ||
            FooterSlogan.Foreground is not LinearGradientBrush gold ||
            !gold.GradientStops.Select(s => s.Color.ToString()).SequenceEqual(new[] { "#FFD0B982", "#FFC6AD78", "#FFBFA66F" }))
            throw new InvalidOperationException("Footer signature must remain light, restrained champagne gold without effects.");
        if (footerBounds.Top < artworkBottom || footerBounds.Bottom > surfaceBounds.Bottom + 1 ||
            footerBounds.Left > logoBounds.Left + 25 || sloganBounds.Left < logoBounds.Right + 8 ||
            sloganBounds.Right > surfaceBounds.Right + 1 || sloganBounds.Top < surfaceBounds.Top ||
            sloganBounds.Bottom > surfaceBounds.Bottom || sloganBounds.IntersectsWith(footerBounds) ||
            FooterSlogan.TextWrapping != TextWrapping.NoWrap || FooterSlogan.FontSize > ProductTitle.FontSize)
            throw new InvalidOperationException("Footer slogan/status overlaps, clips or exceeds the title size.");
    }
}
