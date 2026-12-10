using EXPC.IPBanManager.Core;
using System.Globalization;
using System.IO;
using System.Resources;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace EXPC.IPBanManager.App;

// Deterministic presentation only. Protection calculations and the allowlisted DTO are unchanged.
public static class ProtectionCardRenderer
{
    public const int Width = 1080, Height = 1450;
    public const string LogoResource = "brand/logo_footer_left_ui.png";
    public sealed record Presentation(string Title, string Subtitle, string Status, string Enforcement, string Policy,
        string Service, string PolicyStatus, string FirewallStatus, string Privacy, string Slogan, string[] MetricLabels, string[] MetricValues);

    public static Presentation Describe(ProtectionCardData data) => new("EXPC IPBan Manager", L.Get("BrandTagline"),
        data.Status == "PROTECTED" ? L.Get("CardProtectedHero") : L.Display(data.Status),
        L.Get(data.EnforcementReason == "ENFORCEMENT_CONFIRMED" ? "CardEnforcementConfirmed" : "issue." + data.EnforcementReason),
        L.Get(data.PolicyActive ? "CardPolicyActive" : "CardPolicyInactive"),
        L.Get(data.Status is "PROTECTED" or "READY" ? "HeaderRunning" : "CardUnverified"),
        data.PolicyActive ? L.Get("CardActive") : L.Display("— NOT CONFIGURED"),
        L.Get(data.EnforcementReason == "ENFORCEMENT_CONFIRMED" ? "CardVerified" : "CardUnverified"),
        L.Get("CardPrivacy"), L.Get("CardSlogan"),
        new[] { "FailedLoginMetric", "UniqueSourceMetric", "ActiveBlockMetric", "NewBlockMetric" }.Select(L.Get).ToArray(),
        new int?[] { data.FailedLogins, data.UniqueSources, data.ActiveBlocks, data.NewBans }.Select(x => x?.ToString(CultureInfo.InvariantCulture) ?? "—").ToArray());

    private static BitmapSource Logo()
    {
        var assembly = typeof(ProtectionCardRenderer).Assembly;
        var resources = new ResourceManager(assembly.GetName().Name + ".g", assembly);
        using var source = resources.GetStream(LogoResource, CultureInfo.InvariantCulture)
            ?? throw new InvalidOperationException("Approved EXPC logo resource missing.");
        var image = BitmapFrame.Create(source, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);
        image.Freeze(); return image;
    }
    public static byte[] Png(ProtectionCardData data, string? language = null)
    {
        using var locale = L.UseRenderLanguage(language ?? L.Language);
        var logo = Logo(); var text = Describe(data); var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen())
        {
            dc.DrawRectangle(Gradient("#051626", "#020A11"), null, new Rect(0, 0, Width, Height));
            dc.DrawRoundedRectangle(null, new Pen(Color("#195878"), 2), new Rect(8, 8, Width - 16, Height - 16), 28, 28);
            Line(text.Title, 44, 40, 54, "#60F8A1", 992, 82, true);
            Line(text.Subtitle, 44, 128, 27, "#BEDCE7", 992, 44);
            dc.DrawLine(new Pen(Color("#226170"), 1), new Point(44, 185), new Point(1036, 185));

            string accent = data.Status == "PROTECTED" ? "#35E78C" : data.Status == "READY" ? "#69CEDD" : "#EABA60";
            Box(26, 208, 1028, 260, accent, "#08332C");
            var shield = Geometry.Parse("M 110,250 L 174,272 L 168,325 Q 155,360 110,382 Q 65,360 52,325 L 46,272 Z");
            dc.DrawGeometry(Gradient(data.Status == "PROTECTED" ? "#35C878" : "#416B79", "#092E36"), new Pen(Color(accent), 4), shield);
            if (data.Status == "PROTECTED")
                dc.DrawGeometry(null, new Pen(Color("#D9FFE9"), 10) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round, LineJoin = PenLineJoin.Round },
                    Geometry.Parse("M 76,308 L 100,333 L 145,287"));
            else Line(data.Status == "READY" ? "—" : "!", 83, 273, 60, "#D9FFE9", 60, 96, true);
            Line(text.Status, 210, 244, 42, accent, 800, 68, true);
            Line(text.Enforcement, 210, 325, 23, "#BEDCE7", 800, 78);
            Line(text.Policy, 210, 417, 21, data.PolicyActive ? "#35E78C" : "#A0BAC7", 800, 36);

            string[] accents = ["#EABA60", "#B180F3", "#D97483", "#E48A66"];
            string[] backgrounds = ["#302619", "#221B3B", "#331B29", "#32201F"];
            string[] icons = ["\uE9D9", "\uE716", "\uE72E", "\uE7C1"];
            for (int i = 0; i < 4; i++)
            {
                double x = 26 + i * 261;
                Box(x, 486, 245, 235, accents[i], backgrounds[i]);
                Line(icons[i], x + 96, 507, 40, accents[i], 60, 54, font: "Segoe MDL2 Assets");
                Line(text.MetricLabels[i], x + 16, 569, 21, "#D9E9F1", 213, 66, center: true);
                Line(text.MetricValues[i], x + 16, 640, 49, accents[i], 213, 70, true, true);
            }
            Box(26, 760, 1028, 321, "#247F9B", "#092433");
            bool installationVerified = data.Status is "PROTECTED" or "READY";
            Row(786, "IPBan", data.IPBanVersion, text.Service, installationVerified ? "#35E78C" : "#A0BAC7");
            Row(861, L.Get("PolicyTitle"), L.Get("CardPolicySequence"), text.PolicyStatus, data.PolicyActive ? "#35E78C" : "#A0BAC7");
            bool enforced = data.EnforcementReason == "ENFORCEMENT_CONFIRMED";
            Row(936, "Windows Firewall", L.Get("CardEnforcementLabel"), text.FirewallStatus, enforced ? "#35E78C" : "#EABA60");
            Row(1011, L.Get("ObservedAt"), data.At.ToString("yyyy-MM-dd HH:mm zzz", CultureInfo.InvariantCulture), "", "#A0BAC7");

            Box(26, 1100, 1028, 148, "#247F9B", "#092433");
            Line("\uE7F4", 54, 1141, 48, "#A7D0E1", 80, 64, font: "Segoe MDL2 Assets");
            Line(data.Machine, 145, 1126, 27, "#E0F0F6", 475, 44, true);
            Line(data.At.ToString("yyyy-MM-dd HH:mm zzz", CultureInfo.InvariantCulture), 145, 1181, 20, "#A0BAC7", 475, 36);
            dc.DrawLine(new Pen(Color("#245166"), 1), new Point(648, 1124), new Point(648, 1225));
            Line("\uE72E", 674, 1132, 33, "#A7D0E1", 52, 52, font: "Segoe MDL2 Assets");
            Line(text.Privacy, 734, 1128, 20, "#A0BAC7", 290, 98);
            // One approved Design EXPC image, exact aspect ratio, no top/logo duplication.
            dc.DrawImage(logo, new Rect(684, 1270, 350, 350d * 775 / 2030));
            Line(text.Slogan, 44, 1320, 18, "#C6AD78", 600, 62);

            void Row(double y, string name, string value, string status, string statusColor)
            {
                Line(name, 55, y, 23, "#CDE4EC", 410, 36, true);
                Line(value, 55, y + 35, 17, "#95BECD", 660, 32);
                Line(status, 745, y + 8, 23, statusColor, 280, 64);
                if (y < 1000) dc.DrawLine(new Pen(Color("#183E50"), 1), new Point(52, y + 69), new Point(1028, y + 69));
            }
            void Box(double x, double y, double width, double height, string edge, string bg) =>
                dc.DrawRoundedRectangle(Gradient(bg, "#03141F"), new Pen(Color(edge), 1.5), new Rect(x, y, width, height), 13, 13);
            void Line(string text, double x, double y, double size, string color, double width, double height, bool bold = false, bool center = false, string font = "Segoe UI")
            {
                var formatted = new FormattedText(text, CultureInfo.InvariantCulture, FlowDirection.LeftToRight,
                    new Typeface(new FontFamily(font), FontStyles.Normal, bold ? FontWeights.SemiBold : FontWeights.Normal, FontStretches.Normal), size, Color(color), 1)
                { MaxTextWidth = width, MaxTextHeight = height, Trimming = TextTrimming.None, TextAlignment = center ? TextAlignment.Center : TextAlignment.Left };
                dc.DrawText(formatted, new Point(x, y));
            }
        }
        var bitmap = new RenderTargetBitmap(Width, Height, 96, 96, PixelFormats.Pbgra32); bitmap.Render(visual);
        var encoder = new PngBitmapEncoder(); encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using var stream = new MemoryStream(); encoder.Save(stream); return stream.ToArray();
    }
    private static Brush Color(string value) => new SolidColorBrush((Color)ColorConverter.ConvertFromString(value));
    private static Brush Gradient(string first, string last) => new LinearGradientBrush((Color)ColorConverter.ConvertFromString(first), (Color)ColorConverter.ConvertFromString(last), 45);
}
