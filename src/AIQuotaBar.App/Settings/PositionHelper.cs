namespace AIQuotaBar.App.Settings;

using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows.Forms;

// WPF desktop DIPs can overlap on monitors with different scale factors. Store a monitor-relative
// DIP offset as well as the legacy WPF coordinates so restoration can identify the physical monitor.
public sealed record FloatingMonitorAnchor(string Monitor, double OffsetX, double OffsetY);

public static class PositionHelper
{
    [DllImport("user32.dll")]
    private static extern IntPtr MonitorFromPoint(Point point, uint flags);

    [DllImport("shcore.dll")]
    private static extern int GetDpiForMonitor(IntPtr monitor, int type, out uint dpiX, out uint dpiY);

    private static Rectangle? PrimaryDipWorkArea() => Screen.PrimaryScreen is { } s ? GetDipWorkArea(s) : null;

    private static Rectangle GetDipWorkArea(Screen screen)
    {
        var (x, y) = MonitorDpi(screen);
        return ToDipWorkArea(screen.WorkingArea, x, y);
    }

    internal static (uint X, uint Y) MonitorDpi(Screen screen)
    {
        var monitor = MonitorFromPoint(screen.Bounds.Location, 2);
        return GetDpiForMonitor(monitor, 0, out var x, out var y) == 0 && x > 0 && y > 0 ? (x, y) : (96u, 96u);
    }

    internal static Point ResolveAnchor(FloatingMonitorAnchor? anchor, string device, Rectangle area,
        uint dpiX, uint dpiY, double width, double height)
    {
        double scaleX = dpiX / 96d, scaleY = dpiY / 96d;
        if (anchor?.Monitor == device && double.IsFinite(anchor.OffsetX) && double.IsFinite(anchor.OffsetY))
        {
            var dipArea = ToDipWorkArea(new Rectangle(0, 0, area.Width, area.Height), dpiX, dpiY);
            if (IsWindowMeaningfullyVisible(anchor.OffsetX, anchor.OffsetY, width, height, [dipArea]))
                return new Point(area.Left + (int)Math.Round(anchor.OffsetX * scaleX),
                    area.Top + (int)Math.Round(anchor.OffsetY * scaleY));
        }
        return new Point(Math.Max(area.Left, area.Right - (int)Math.Round((width + 24) * scaleX)),
            area.Top + (int)Math.Round(24 * scaleY));
    }

    internal static Rectangle ToDipWorkArea(Rectangle pixels, uint dpiX, uint dpiY) =>
        Rectangle.FromLTRB((int)Math.Round(pixels.Left * 96d / dpiX), (int)Math.Round(pixels.Top * 96d / dpiY),
            (int)Math.Round(pixels.Right * 96d / dpiX), (int)Math.Round(pixels.Bottom * 96d / dpiY));

    public const double DefaultMinVisibleWidth = 60.0;
    public const double DefaultMinVisibleHeight = 40.0;

    /// <summary>
    /// Determines whether a meaningful, usable portion of the window intersects at least one active screen working area.
    /// Supports negative coordinates (valid for secondary monitors placed to the left or top of primary).
    /// </summary>
    public static bool IsWindowMeaningfullyVisible(
        double left,
        double top,
        double width,
        double height,
        IEnumerable<Rectangle> workingAreas,
        double minVisibleWidth = DefaultMinVisibleWidth,
        double minVisibleHeight = DefaultMinVisibleHeight)
    {
        if (double.IsNaN(left) || double.IsInfinity(left) ||
            double.IsNaN(top) || double.IsInfinity(top) ||
            double.IsNaN(width) || double.IsInfinity(width) || width <= 0 ||
            double.IsNaN(height) || double.IsInfinity(height) || height <= 0)
        {
            return false;
        }

        var windowRect = new Rectangle(
            (int)Math.Floor(left),
            (int)Math.Floor(top),
            (int)Math.Ceiling(width),
            (int)Math.Ceiling(height));

        foreach (var workArea in workingAreas)
        {
            var intersection = Rectangle.Intersect(workArea, windowRect);
            if (!intersection.IsEmpty &&
                intersection.Width >= minVisibleWidth &&
                intersection.Height >= minVisibleHeight)
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// Verifies that the window is meaningfully visible. If it is already visible on any current screen,
    /// preserves its current coordinates. If off-screen (or on a disconnected monitor), recovers it to a safe on-screen location.
    /// </summary>
    public static (double Left, double Top) EnsureWindowVisible(
        double currentLeft,
        double currentTop,
        double windowWidth = 330,
        double windowHeight = 160,
        Func<Rectangle[]>? getScreenBounds = null,
        Func<Rectangle>? getPrimaryScreenBounds = null)
    {
        var screens = getScreenBounds?.Invoke()
            ?? Screen.AllScreens.Select(GetDipWorkArea).ToArray();

        if (screens.Length > 0 && IsWindowMeaningfullyVisible(currentLeft, currentTop, windowWidth, windowHeight, screens))
        {
            return (currentLeft, currentTop);
        }

        return GetSafePosition(null, null, windowWidth, windowHeight, getScreenBounds, getPrimaryScreenBounds);
    }

    public static (double Left, double Top) GetSafePosition(
        double? savedLeft,
        double? savedTop,
        double windowWidth = 330,
        double windowHeight = 160,
        Func<Rectangle[]>? getScreenBounds = null,
        Func<Rectangle>? getPrimaryScreenBounds = null)
    {
        var screens = getScreenBounds?.Invoke() 
            ?? Screen.AllScreens.Select(GetDipWorkArea).ToArray();

        // 1. If saved position exists, verify it intersects ANY active screen working area
        // (Note: Negative coordinates are completely valid for secondary monitors to the left/top of primary)
        if (savedLeft.HasValue && savedTop.HasValue && screens.Length > 0)
        {
            if (IsWindowMeaningfullyVisible(savedLeft.Value, savedTop.Value, windowWidth, windowHeight, screens))
            {
                return (savedLeft.Value, savedTop.Value);
            }
        }

        // 2. Fallback: Place at the top-right of the Windows Primary screen working area
        var primaryArea = getPrimaryScreenBounds?.Invoke()
            ?? (PrimaryDipWorkArea()
                ?? (screens.Length > 0 ? screens[0] : new Rectangle(0, 0, 1920, 1080)));

        var defaultLeft = primaryArea.Right - windowWidth - 24;
        var defaultTop = primaryArea.Top + 24;

        return (Math.Max(primaryArea.Left, defaultLeft), Math.Max(primaryArea.Top, defaultTop));
    }

    public static (double Left, double Top) GetCenteredPosition(
        double windowWidth = 300,
        double windowHeight = 160,
        Func<Rectangle>? getPrimaryScreenBounds = null)
    {
        var primaryArea = getPrimaryScreenBounds?.Invoke()
            ?? (PrimaryDipWorkArea()
                ?? new Rectangle(0, 0, 1920, 1080));

        var centeredLeft = primaryArea.Left + (primaryArea.Width - windowWidth) / 2.0;
        var centeredTop = primaryArea.Top + (primaryArea.Height - windowHeight) / 2.0;

        return (Math.Max(primaryArea.Left, centeredLeft), Math.Max(primaryArea.Top, centeredTop));
    }

    public static (int TargetX, int TargetY) CalculateCenteredPhysicalPosition(
        int windowWidthPx,
        int windowHeightPx,
        int workAreaLeft,
        int workAreaTop,
        int workAreaRight,
        int workAreaBottom)
    {
        int workAreaWidth = workAreaRight - workAreaLeft;
        int workAreaHeight = workAreaBottom - workAreaTop;

        int targetX = workAreaLeft + (workAreaWidth - windowWidthPx) / 2;
        int targetY = workAreaTop + (workAreaHeight - windowHeightPx) / 2;

        return (targetX, targetY);
    }
}
