using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace AntigravityUsageTray;

/// <summary>
/// Draws the usage number as a tray icon. Windows gives each tray icon one small square and no
/// way to show text, so the number is rendered as large as the square allows, with a thin
/// contrasting outline to stay legible on any taskbar.
/// </summary>
public static class TrayIconRenderer
{
    private const int IconSize = 64;
    private const int Supersample = 4;
    private const float HorizontalTrackingScale = 0.96f;

    private static readonly string[] FontCandidates =
    [
        "Bahnschrift SemiBold SemiCondensed",
        "Bahnschrift SemiCondensed",
        "Arial Narrow",
        "Segoe UI",
    ];

    /// <param name="text">The number to draw, e.g. "57" or "56.9".</param>
    /// <param name="isPaused">Adds an amber pause badge when Antigravity is not running.</param>
    public static Icon Render(string text, bool isPaused = false, TrayIconColor colorPreference = TrayIconColor.Auto)
    {
        const int renderSize = IconSize * Supersample;
        var textColor = ResolveTextColor(colorPreference);
        var outlineWidth = 1.25f * Supersample;

        // Draw at 4x and scale down: crisper edges than rendering text at tray size directly.
        using var renderBitmap = new Bitmap(renderSize, renderSize);
        using (var graphics = Graphics.FromImage(renderBitmap))
        {
            graphics.Clear(Color.Transparent);
            graphics.SmoothingMode = SmoothingMode.AntiAlias;
            graphics.CompositingQuality = CompositingQuality.HighQuality;
            graphics.PixelOffsetMode = PixelOffsetMode.HighQuality;
            graphics.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;

            using var glyphs = LayOutText(text, renderSize);
            FillGlyphs(graphics, glyphs.Whole, textColor, textColor, outlineWidth);
            if (glyphs.Fraction is not null)
            {
                FillGlyphs(graphics, glyphs.Fraction, ResolveFractionColor(textColor), textColor, outlineWidth * 0.85f);
            }
        }

        using var bitmap = new Bitmap(IconSize, IconSize);
        using (var graphics = Graphics.FromImage(bitmap))
        {
            graphics.Clear(Color.Transparent);
            graphics.InterpolationMode = InterpolationMode.HighQualityBicubic;
            graphics.CompositingQuality = CompositingQuality.HighQuality;
            graphics.PixelOffsetMode = PixelOffsetMode.HighQuality;
            graphics.SmoothingMode = SmoothingMode.HighQuality;
            graphics.DrawImage(renderBitmap, new Rectangle(0, 0, IconSize, IconSize));

            if (isPaused)
            {
                DrawPauseBadge(graphics, textColor);
            }
        }

        var handle = bitmap.GetHicon();
        try
        {
            using var handleIcon = Icon.FromHandle(handle);
            return (Icon)handleIcon.Clone();
        }
        finally
        {
            DestroyIcon(handle);
        }
    }

    public static Color ResolveTextColor(TrayIconColor colorPreference) => colorPreference switch
    {
        TrayIconColor.White => Color.White,
        TrayIconColor.Black => Color.Black,
        _ => IsDarkTaskbar() ? Color.White : Color.Black,
    };

    public static bool IsDarkTaskbar()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
            if (key?.GetValue("SystemUsesLightTheme") is int usesLightTheme)
            {
                return usesLightTheme == 0;
            }
        }
        catch (Exception ex) when (ex is System.Security.SecurityException or UnauthorizedAccessException or System.IO.IOException)
        {
            // Fall through to the default.
        }

        // Windows 10 and 11 ship with a dark taskbar.
        return true;
    }

    /// <summary>Halo drawn around the glyphs so they stand out from the taskbar behind them.</summary>
    public static Color ResolveOutlineColor(Color textColor) =>
        textColor == Color.White ? Color.FromArgb(235, 12, 12, 16) : Color.FromArgb(175, 255, 255, 255);

    /// <summary>Slightly muted colour for the decimal part, so the whole number reads first.</summary>
    public static Color ResolveFractionColor(Color textColor) =>
        textColor == Color.White ? Color.FromArgb(210, 210, 210) : Color.FromArgb(110, 110, 110);

    private static void DrawPauseBadge(Graphics graphics, Color textColor)
    {
        const float dotSize = 14f;
        const float dotX = IconSize - dotSize - 1f;
        const float dotY = 1f;

        using var dotBrush = new SolidBrush(Color.FromArgb(245, 158, 11));
        using var borderPen = new Pen(textColor == Color.White ? Color.FromArgb(30, 30, 30) : Color.White, 2f);
        graphics.FillEllipse(dotBrush, dotX, dotY, dotSize, dotSize);
        graphics.DrawEllipse(borderPen, dotX, dotY, dotSize, dotSize);

        using var barPen = new Pen(Color.White, 1.5f);
        graphics.DrawLine(barPen, dotX + 4.5f, dotY + 4f, dotX + 4.5f, dotY + 10f);
        graphics.DrawLine(barPen, dotX + 8.5f, dotY + 4f, dotX + 8.5f, dotY + 10f);
    }

    private static void FillGlyphs(Graphics graphics, GraphicsPath path, Color fill, Color textColor, float outlineWidth)
    {
        using var outlinePen = new Pen(ResolveOutlineColor(textColor), outlineWidth)
        {
            LineJoin = LineJoin.Round,
            StartCap = LineCap.Round,
            EndCap = LineCap.Round,
        };
        graphics.DrawPath(outlinePen, path);

        using var fillBrush = new SolidBrush(fill);
        graphics.FillPath(fillBrush, path);
    }

    /// <summary>The glyph outlines of a number: the whole part, and the ".9" part when there is one.</summary>
    private sealed class TextGlyphs : IDisposable
    {
        public TextGlyphs(GraphicsPath whole, GraphicsPath? fraction)
        {
            Whole = whole;
            Fraction = fraction;
        }

        public GraphicsPath Whole { get; }

        public GraphicsPath? Fraction { get; }

        public RectangleF Bounds
        {
            get
            {
                var bounds = Whole.GetBounds();
                return Fraction is null ? bounds : RectangleF.Union(bounds, Fraction.GetBounds());
            }
        }

        public void Transform(Matrix matrix)
        {
            Whole.Transform(matrix);
            Fraction?.Transform(matrix);
        }

        public void Dispose()
        {
            Whole.Dispose();
            Fraction?.Dispose();
        }
    }

    /// <summary>Finds the largest font size at which the text fills the square, and centres it.</summary>
    private static TextGlyphs LayOutText(string text, int size)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return new TextGlyphs(new GraphicsPath(), null);
        }

        var minFontSize = Math.Max(12f, size * 0.09f);
        for (var fontSize = size * 0.92f; ; fontSize -= 1f)
        {
            var glyphs = CreateGlyphs(text, fontSize);
            var bounds = glyphs.Bounds;
            if ((bounds.Width <= size && bounds.Height <= size) || fontSize <= minFontSize)
            {
                using var centre = new Matrix();
                centre.Translate((size - bounds.Width) / 2f - bounds.X, (size - bounds.Height) / 2f - bounds.Y);
                glyphs.Transform(centre);
                return glyphs;
            }

            glyphs.Dispose();
        }
    }

    private static TextGlyphs CreateGlyphs(string text, float fontSize)
    {
        using var font = CreateFont(fontSize);
        using var format = new StringFormat(StringFormat.GenericTypographic);

        var dotIndex = text.IndexOf('.');
        var whole = new GraphicsPath();
        whole.AddString(dotIndex > 0 ? text.Substring(0, dotIndex) : text, font.FontFamily, (int)font.Style, fontSize, PointF.Empty, format);

        GraphicsPath? fraction = null;
        if (dotIndex > 0)
        {
            fraction = new GraphicsPath();
            fraction.AddString(text.Substring(dotIndex), font.FontFamily, (int)font.Style, fontSize, PointF.Empty, format);

            // Tuck the decimal part against the whole number, slightly tighter than normal spacing.
            using var shift = new Matrix();
            shift.Translate(whole.GetBounds().Right - fraction.GetBounds().Left - fontSize * 0.08f, 0);
            fraction.Transform(shift);
        }

        var glyphs = new TextGlyphs(whole, fraction);

        // Narrow the digits a touch around their common centre so one more digit fits the square.
        var bounds = glyphs.Bounds;
        using var tracking = new Matrix();
        tracking.Translate(bounds.X + bounds.Width / 2f, bounds.Y + bounds.Height / 2f);
        tracking.Scale(HorizontalTrackingScale, 1f);
        tracking.Translate(-(bounds.X + bounds.Width / 2f), -(bounds.Y + bounds.Height / 2f));
        glyphs.Transform(tracking);
        return glyphs;
    }

    private static Font CreateFont(float sizeInPixels)
    {
        foreach (var name in FontCandidates)
        {
            try
            {
                // GDI+ silently substitutes a default font for a missing family, so check what we got.
                using var probe = new Font(name, sizeInPixels, FontStyle.Bold, GraphicsUnit.Pixel);
                if (probe.FontFamily.Name.StartsWith(name.Split(' ')[0], StringComparison.OrdinalIgnoreCase))
                {
                    return new Font(probe.FontFamily, sizeInPixels, FontStyle.Bold, GraphicsUnit.Pixel);
                }
            }
            catch (ArgumentException)
            {
                // The family exists but has no bold style; try the next one.
            }
        }

        return new Font(FontFamily.GenericSansSerif, sizeInPixels, FontStyle.Bold, GraphicsUnit.Pixel);
    }

    [DllImport("user32.dll")]
    private static extern bool DestroyIcon(IntPtr handle);
}
