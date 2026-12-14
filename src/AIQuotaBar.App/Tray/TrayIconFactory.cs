namespace AIQuotaBar.App.Tray;

using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Runtime.InteropServices;
using AIQuotaBar.App.Health;

public static class TrayIconFactory
{
    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DestroyIcon(IntPtr hIcon);

    public static Icon CreateIcon(QuotaHealthLevel healthLevel)
    {
        using var bitmap = new Bitmap(32, 32);
        using (var g = Graphics.FromImage(bitmap))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(Color.Transparent);
            using var bgBrush = new SolidBrush(Color.FromArgb(24, 24, 27));
            using var borderPen = new Pen(Color.FromArgb(63, 63, 70), 1.5f);
            var rect = new Rectangle(1, 1, 29, 29);
            g.FillEllipse(bgBrush, rect);
            g.DrawEllipse(borderPen, rect);
            var accentColor = QuotaHealthHelper.GetDrawingColor(healthLevel);
            using var barBrush = new SolidBrush(accentColor);
            g.FillRoundedRectangle(barBrush, new Rectangle(6, 8, 19, 3), new Size(1, 1));
            g.FillRoundedRectangle(barBrush, new Rectangle(6, 14, 15, 3), new Size(1, 1));
            g.FillRoundedRectangle(barBrush, new Rectangle(6, 20, 11, 3), new Size(1, 1));
        }
        return CreateIconFromBitmap(bitmap);
    }

    public static Icon CreateNumericIcon(int percent, QuotaHealthLevel healthLevel)
    {
        var label = FormatPercentLabel(percent);
        using var bitmap = new Bitmap(32, 32);
        using (var g = Graphics.FromImage(bitmap))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
            g.Clear(Color.Transparent);
            var rect = new Rectangle(1, 1, 29, 29);
            using var bgBrush = new SolidBrush(Color.FromArgb(24, 24, 27));
            using var ringPen = new Pen(QuotaHealthHelper.GetDrawingColor(healthLevel), 2.2f);
            g.FillEllipse(bgBrush, rect);
            g.DrawEllipse(ringPen, rect);
            var fontSize = label.Length == 3 ? 14f : 19f;
            using var font = new Font("Segoe UI", fontSize, FontStyle.Bold, GraphicsUnit.Pixel);
            using var brush = new SolidBrush(Color.White);
            var measured = g.MeasureString(label, font);
            g.DrawString(label, font, brush, (32 - measured.Width) / 2f, (32 - measured.Height) / 2f - 1f);
        }
        return CreateIconFromBitmap(bitmap);
    }

    internal static string FormatPercentLabel(int percent)
    {
        percent = Math.Clamp(percent, 0, 100);
        return percent.ToString(System.Globalization.CultureInfo.InvariantCulture);
    }

    private static Icon CreateIconFromBitmap(Bitmap bitmap)
    {
        var hIcon = bitmap.GetHicon();
        try
        {
            using var tempIcon = Icon.FromHandle(hIcon);
            return (Icon)tempIcon.Clone();
        }
        finally
        {
            DestroyIcon(hIcon);
        }
    }
}
