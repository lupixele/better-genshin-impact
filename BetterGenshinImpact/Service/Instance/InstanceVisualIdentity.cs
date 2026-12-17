using System;
using System.Security.Cryptography;
using System.Text;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace BetterGenshinImpact.Service.Instance;

/// <summary>
/// Describes the visual identity shared by the current instance across windows, title bars, and trays.
/// </summary>
public sealed class InstanceVisualIdentity
{
    /// <summary>
    /// The base pixel size of the runtime icon.
    /// </summary>
    private const int IconSize = 128;

    /// <summary>
    /// The address of an existing BetterGI Logo resource that serves as the subject of all instance icons.
    /// </summary>
    private static readonly Uri LogoUri = new("pack://application:,,,/Resources/Images/logo.png", UriKind.Absolute);

    /// <summary>
    /// Initializes an immutable instance visual identity.
    /// </summary>
    private InstanceVisualIdentity(
        bool isPrimary,
        string applicationTitle,
        string displayName,
        string windowTitle,
        string trayTooltipText,
        Brush accentBrush,
        ImageSource defaultIconSource,
        ImageSource iconSource)
    {
        IsPrimary = isPrimary;
        ApplicationTitle = applicationTitle;
        DisplayName = displayName;
        WindowTitle = windowTitle;
        TrayTooltipText = trayTooltipText;
        AccentBrush = accentBrush;
        DefaultIconSource = defaultIconSource;
        IconSource = iconSource;
    }

    /// <summary>
    /// Whether the current instance is the primary instance.
    /// </summary>
    public bool IsPrimary { get; }

    /// <summary>
    /// App title that does not include the instance identity.
    /// </summary>
    public string ApplicationTitle { get; }

    /// <summary>
    /// The name of the current instance as displayed in title bar labels and menus.
    /// </summary>
    public string DisplayName { get; }

    /// <summary>
    /// The full title of the current instance as shown in the Windows title, taskbar, and Alt+Tab.
    /// </summary>
    public string WindowTitle { get; }

    /// <summary>
    /// The tray tooltip text for the current instance.
    /// </summary>
    public string TrayTooltipText { get; }

    /// <summary>
    /// A stable accent color brush for the current instance.
    /// </summary>
    public Brush AccentBrush { get; }

    /// <summary>
    /// The original BetterGI logo without any instance identity.
    /// </summary>
    public ImageSource DefaultIconSource { get; }

    /// <summary>
    /// An icon generated based on the BetterGI Logo, instance type badge, and instance accent color.
    /// </summary>
    public ImageSource IconSource { get; }

    /// <summary>
    /// Create a visual identity based on instance context that persists throughout the lifetime of the current process.
    /// </summary>
    /// <param name="context">Current instance context. </param>
    /// <param name="applicationTitle">App title and version information. </param>
    /// <returns> Provides a visual identity for windows and trays to be bound together. </returns>
    public static InstanceVisualIdentity Create(InstanceContext context, string applicationTitle)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentException.ThrowIfNullOrWhiteSpace(applicationTitle);

        var displayName = GetDisplayName(context);
        var windowIdentity = GetWindowIdentity(context, displayName);
        var accentColor = GetAccentColor(context);
        var accentBrush = new SolidColorBrush(accentColor);
        accentBrush.Freeze();
        var logo = LoadLogo();

        return new InstanceVisualIdentity(
            context.IsRoot,
            applicationTitle,
            displayName,
            $"{windowIdentity} — {applicationTitle}",
            $"{displayName} — BetterGI",
            accentBrush,
            logo,
            CreateIcon(logo, context.InstanceType, accentColor));
    }

    /// <summary>
    /// Construct instance names suitable for display in compact labels and menus.
    /// </summary>
    private static string GetDisplayName(InstanceContext context)
    {
        return context.InstanceType switch
        {
            BetterGiInstanceType.Primary => "master instance",
            BetterGiInstanceType.ChildSession => $"Desktop clone · Session {context.WindowsSessionId}",
            BetterGiInstanceType.WebView => $"Yunyuanshen ·{context.InstanceName ?? "Unnamed"}",
            _ => "BetterGI instance"
        };
    }

    /// <summary>
    /// Construct a title prefix that displays instance differences up front for quick identification from the taskbar and Alt+Tab.
    /// </summary>
    private static string GetWindowIdentity(InstanceContext context, string displayName)
    {
        return context.InstanceType == BetterGiInstanceType.WebView && !string.IsNullOrWhiteSpace(context.InstanceName)
            ? $"{context.InstanceName}·Yun Yuanshen"
            : displayName;
    }

    /// <summary>
    /// The main instance uses comfortable blue; the desktop clone uses turquoise, and Yun Yuanshen uses warm colors.
    /// </summary>
    private static Color GetAccentColor(InstanceContext context)
    {
        if (context.IsRoot)
        {
            return Color.FromRgb(79, 126, 219);
        }

        var stableKey = context.InstanceType switch
        {
            BetterGiInstanceType.ChildSession => $"child-session:{context.WindowsSessionId}",
            BetterGiInstanceType.WebView => $"web-view:{context.InstanceName?.Trim().ToUpperInvariant()}",
            _ => $"instance:{context.InstanceType}:{context.WindowsSessionId}"
        };
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(stableKey));
        var colors = context.InstanceType == BetterGiInstanceType.WebView
            ? WebViewInstanceColors
            : ChildSessionInstanceColors;
        var colorIndex = (hash[0] << 8 | hash[1]) % colors.Length;
        return colors[colorIndex];
    }

    /// <summary>
    /// A soft turquoise accent color used on the desktop clone.
    /// </summary>
    private static readonly Color[] ChildSessionInstanceColors =
    [
        Color.FromRgb(70, 148, 139),
        Color.FromRgb(104, 151, 91),
        Color.FromRgb(72, 139, 113),
        Color.FromRgb(92, 146, 123)
    ];

    /// <summary>
    /// The Yuanyuanshin instance uses a soft and warm accent color to avoid confusion with the blue color of the main instance.
    /// </summary>
    private static readonly Color[] WebViewInstanceColors =
    [
        Color.FromRgb(201, 111, 91),
        Color.FromRgb(190, 92, 122),
        Color.FromRgb(181, 131, 69),
        Color.FromRgb(165, 107, 159),
        Color.FromRgb(194, 125, 79),
        Color.FromRgb(174, 95, 105)
    ];

    /// <summary>
    /// Load and freeze the original BetterGI logo for use with single instance mode and the badge icon.
    /// </summary>
    private static ImageSource LoadLogo()
    {
        var logo = new BitmapImage();
        logo.BeginInit();
        logo.UriSource = LogoUri;
        logo.CacheOption = BitmapCacheOption.OnLoad;
        logo.EndInit();
        logo.Freeze();
        return logo;
    }

    /// <summary>
    /// Overlay the type and instance color icons in the lower right corner of the original logo to generate a common icon for windows and trays.
    /// </summary>
    private static ImageSource CreateIcon(
        ImageSource logo,
        BetterGiInstanceType instanceType,
        Color accentColor)
    {
        var visual = new DrawingVisual();
        RenderOptions.SetBitmapScalingMode(visual, BitmapScalingMode.HighQuality);
        using (var drawingContext = visual.RenderOpen())
        {
            var accentBrush = new SolidColorBrush(accentColor);
            var whiteBrush = Brushes.White;

            drawingContext.DrawImage(logo, new Rect(0d, 0d, IconSize, IconSize));

            var badgeCenter = new Point(98d, 98d);
            drawingContext.DrawEllipse(accentBrush, new Pen(whiteBrush, 5d), badgeCenter, 25d, 25d);
            DrawTypeGlyph(drawingContext, instanceType, badgeCenter, whiteBrush);
        }

        var bitmap = new RenderTargetBitmap(IconSize, IconSize, 96d, 96d, PixelFormats.Pbgra32);
        bitmap.Render(visual);
        bitmap.Freeze();
        return bitmap;
    }

    /// <summary>
    /// Use simplified graphics to draw the main instance star, desktop clone, or web version cloud star.
    /// </summary>
    private static void DrawTypeGlyph(
        DrawingContext drawingContext,
        BetterGiInstanceType instanceType,
        Point center,
        Brush glyphBrush)
    {
        switch (instanceType)
        {
            case BetterGiInstanceType.Primary:
                DrawPrimaryGlyph(drawingContext, center, glyphBrush);
                break;
            case BetterGiInstanceType.ChildSession:
                DrawDesktopGlyph(drawingContext, center, glyphBrush);
                break;
            case BetterGiInstanceType.WebView:
                DrawCloudGlyph(drawingContext, center, glyphBrush);
                break;
        }
    }

    /// <summary>
    /// Draw the four-pointed star used by the main instance.
    /// </summary>
    private static void DrawPrimaryGlyph(DrawingContext drawingContext, Point center, Brush glyphBrush)
    {
        var geometry = new StreamGeometry();
        using (var context = geometry.Open())
        {
            context.BeginFigure(new Point(center.X, center.Y - 15d), true, true);
            context.LineTo(new Point(center.X + 5d, center.Y - 5d), true, false);
            context.LineTo(new Point(center.X + 15d, center.Y), true, false);
            context.LineTo(new Point(center.X + 5d, center.Y + 5d), true, false);
            context.LineTo(new Point(center.X, center.Y + 15d), true, false);
            context.LineTo(new Point(center.X - 5d, center.Y + 5d), true, false);
            context.LineTo(new Point(center.X - 15d, center.Y), true, false);
            context.LineTo(new Point(center.X - 5d, center.Y - 5d), true, false);
        }

        geometry.Freeze();
        drawingContext.DrawGeometry(glyphBrush, null, geometry);
    }

    /// <summary>
    /// Draw the monitor corner marker used by the desktop clone.
    /// </summary>
    private static void DrawDesktopGlyph(DrawingContext drawingContext, Point center, Brush glyphBrush)
    {
        var glyphPen = new Pen(glyphBrush, 4d)
        {
            StartLineCap = PenLineCap.Round,
            EndLineCap = PenLineCap.Round,
            LineJoin = PenLineJoin.Round
        };
        glyphPen.Freeze();

        drawingContext.DrawRoundedRectangle(
            null,
            glyphPen,
            new Rect(center.X - 14d, center.Y - 11d, 28d, 20d),
            3d,
            3d);
        drawingContext.DrawLine(glyphPen, new Point(center.X, center.Y + 10d), new Point(center.X, center.Y + 15d));
        drawingContext.DrawLine(glyphPen, new Point(center.X - 7d, center.Y + 15d), new Point(center.X + 7d, center.Y + 15d));
    }

    /// <summary>
    /// Draw the cloud icon used by the web version instance.
    /// </summary>
    private static void DrawCloudGlyph(DrawingContext drawingContext, Point center, Brush glyphBrush)
    {
        drawingContext.DrawEllipse(glyphBrush, null, new Point(center.X - 8d, center.Y + 2d), 9d, 8d);
        drawingContext.DrawEllipse(glyphBrush, null, new Point(center.X, center.Y - 4d), 11d, 11d);
        drawingContext.DrawEllipse(glyphBrush, null, new Point(center.X + 10d, center.Y + 3d), 8d, 7d);
        drawingContext.DrawRoundedRectangle(
            glyphBrush,
            null,
            new Rect(center.X - 16d, center.Y, 32d, 11d),
            5d,
            5d);
    }
}
