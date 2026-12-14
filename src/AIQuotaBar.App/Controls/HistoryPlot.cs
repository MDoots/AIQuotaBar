namespace AIQuotaBar.App.Controls;

using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Input;
using System.Windows.Media;
using AIQuotaBar.App.Pro;

public sealed class HistoryPlot : FrameworkElement
{
    private IReadOnlyList<HistorySample> _samples = [];
    private IReadOnlyList<HistorySample> _comparison = [];
    private DateTimeOffset _end;
    private TimeSpan _range = TimeSpan.FromDays(7);
    private int _threshold;
    private HistorySample? _hover;
    private int _selection = -1;
    private const double Left = 46, Top = 14, Bottom = 26, Right = 12;
    private static readonly Brush DefaultBrush = FrozenBrush(Color.FromRgb(16, 185, 129));
    private static readonly DependencyProperty GridBrushProperty = RegisterBrush("GridBrush", Color.FromRgb(63, 63, 70));
    private static readonly DependencyProperty TextBrushProperty = RegisterBrush("TextBrush", Color.FromRgb(161, 161, 170));
    private static readonly DependencyProperty StrongTextBrushProperty = RegisterBrush("StrongTextBrush", Color.FromRgb(250, 250, 250));
    private static readonly DependencyProperty GapBrushProperty = RegisterBrush("GapBrush", Color.FromRgb(113, 113, 122));
    private static readonly DependencyProperty WarningBrushProperty = RegisterBrush("WarningBrush", Color.FromRgb(245, 158, 11));
    private static readonly DependencyProperty CodexBrushProperty = RegisterBrush("CodexBrush", Color.FromRgb(16, 185, 129));
    private static readonly DependencyProperty AntigravityBrushProperty = RegisterBrush("AntigravityBrush", Color.FromRgb(56, 189, 248));
    private static readonly DependencyProperty ClaudeBrushProperty = RegisterBrush("ClaudeBrush", Color.FromRgb(217, 119, 87));
    private static readonly DependencyProperty GrokBrushProperty = RegisterBrush("GrokBrush", Color.FromRgb(209, 213, 219));
    private static readonly DependencyProperty CopilotBrushProperty = RegisterBrush("CopilotBrush", Color.FromRgb(167, 139, 250));
    private static readonly DependencyProperty CalloutSurfaceBrushProperty = RegisterBrush("CalloutSurfaceBrush", Color.FromRgb(39, 39, 42));
    private double PlotWidth => Math.Max(1, ActualWidth - Left - Right);
    private double PlotHeight => Math.Max(1, ActualHeight - Top - Bottom);

    public HistoryPlot()
    {
        SetResourceReference(GridBrushProperty, "BorderSubtleBrush");
        SetResourceReference(TextBrushProperty, "TextSecondaryBrush");
        SetResourceReference(StrongTextBrushProperty, "TextStrongBrush");
        SetResourceReference(GapBrushProperty, "BorderStrongBrush");
        SetResourceReference(WarningBrushProperty, "StatusWarningBrush");
        SetResourceReference(CodexBrushProperty, "ProviderCodexBrush");
        SetResourceReference(AntigravityBrushProperty, "ProviderAntigravityBrush");
        SetResourceReference(ClaudeBrushProperty, "ProviderClaudeCodeBrush");
        SetResourceReference(GrokBrushProperty, "ProviderGrokBuildBrush");
        SetResourceReference(CopilotBrushProperty, "ProviderGitHubCopilotBrush");
        SetResourceReference(CalloutSurfaceBrushProperty, "SurfaceCardBrush");
    }

    internal void SetObservations(IReadOnlyList<HistorySample> samples, DateTimeOffset end, TimeSpan range,
        int threshold, IReadOnlyList<HistorySample>? comparison = null)
    {
        _samples = samples;
        _comparison = comparison ?? [];
        _end = end;
        _range = range > TimeSpan.Zero ? range : TimeSpan.FromDays(7);
        _threshold = Math.Clamp(threshold, 0, 100);
        _selection = -1;
        _hover = null;
        ToolTip = null;
        AutomationProperties.SetHelpText(this, "Quota remaining history. Use Left and Right to select readings; Home and End select the first and latest reading.");
        InvalidateVisual();
    }

    private double X(long ticks) => Left + (1 - (_end.UtcTicks - ticks) / (double)_range.Ticks) * PlotWidth;
    private double Y(double remaining) => Top + PlotHeight * (1 - Math.Clamp(remaining, 0, 100) / 100);
    private Point At(HistorySample sample) => new(X(sample.UtcTicks), Y(sample.Remaining));

    internal string PointDescription { get; private set; } = "";

    private void SelectPoint(HistorySample point)
    {
        _hover = point;
        var isReset = _selection > 0 && _selection < _samples.Count &&
            QuotaHistory.IsReset(_samples[_selection - 1], _samples[_selection]);
        var resetLabel = isReset ? "↻ Reset · " : string.Empty;
        PointDescription = $"{resetLabel}{new DateTimeOffset(point.UtcTicks, TimeSpan.Zero).ToLocalTime():G} · {point.Remaining:0.##}%";
        ToolTip = PointDescription;
        AutomationProperties.SetHelpText(this, PointDescription);
        InvalidateVisual();
    }

    internal void Navigate(Key key)
    {
        if (_samples.Count == 0 || key is not (Key.Left or Key.Right or Key.Home or Key.End)) return;
        var index = _selection;
        index = key switch
        {
            Key.Home => 0,
            Key.End => _samples.Count - 1,
            Key.Left => Math.Max(0, index - 1),
            _ => Math.Min(_samples.Count - 1, index + 1)
        };
        _selection = index;
        SelectPoint(_samples[index]);
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (_samples.Count == 0 || e.Key is not (Key.Left or Key.Right or Key.Home or Key.End)) return;
        Navigate(e.Key);
        e.Handled = true;
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        var x = e.GetPosition(this).X;
        if (_samples.Count == 0) return;
        int low = 0, high = _samples.Count - 1;
        while (low < high)
        {
            int middle = low + (high - low) / 2;
            if (X(_samples[middle].UtcTicks) < x) low = middle + 1;
            else high = middle;
        }
        _selection = low > 0 && Math.Abs(X(_samples[low - 1].UtcTicks) - x) < Math.Abs(X(_samples[low].UtcTicks) - x) ? low - 1 : low;
        var point = _samples[_selection];
        if (_hover == point) return;
        SelectPoint(point);
    }

    protected override void OnMouseLeave(MouseEventArgs e)
    {
        base.OnMouseLeave(e);
        _selection = -1;
        _hover = null;
        InvalidateVisual();
    }

    protected override void OnRender(DrawingContext dc)
    {
        base.OnRender(dc);
        dc.DrawRectangle(Brushes.Transparent, null, new Rect(RenderSize));
        var gridBrush = GetValue(GridBrushProperty) as Brush ?? Brushes.DimGray;
        var textBrush = GetValue(TextBrushProperty) as Brush ?? Brushes.Silver;
        var strongTextBrush = GetValue(StrongTextBrushProperty) as Brush ?? Brushes.White;
        var warningBrush = GetValue(WarningBrushProperty) as Brush ?? Brushes.Goldenrod;
        var rule = new Pen(gridBrush, 1);
        void Label(string text, double x, double y, bool alignRight = false, Brush? brush = null)
        {
            var label = new FormattedText(text, CultureInfo.CurrentCulture, FlowDirection.LeftToRight,
                new Typeface("Segoe UI"), 11, brush ?? textBrush, VisualTreeHelper.GetDpi(this).PixelsPerDip);
            dc.DrawText(label, new Point(alignRight ? x - label.Width : x, y));
        }

        foreach (var value in new[] { 0, 50, 100 })
        {
            dc.DrawLine(rule, new Point(Left, Y(value)), new Point(Left + PlotWidth, Y(value)));
            Label($"{value}%", 4, Y(value) - 7);
        }

        if (_end == default) return;
        Label((_end - _range).ToLocalTime().ToString("d MMM HH:mm"), Left, ActualHeight - 19);
        Label(_end.ToLocalTime().ToString("d MMM HH:mm"), Left + PlotWidth, ActualHeight - 19, true);
        var thresholdPen = new Pen(warningBrush, 1) { DashStyle = DashStyles.Dash };
        var thresholdY = Y(_threshold);
        dc.DrawLine(thresholdPen, new Point(Left, thresholdY), new Point(Left + PlotWidth, thresholdY));
        Label($"Alert threshold · {_threshold}%", Left + PlotWidth - 2, Math.Max(Top, thresholdY - 17), true, warningBrush);

        DrawSeries(dc, _samples, ProviderAccent(_samples), comparison: false);
        if (_comparison.Count > 0)
            DrawSeries(dc, _comparison, ProviderAccent(_comparison), comparison: true);

        if (_hover is { } hovered)
        {
            var stroke = new Pen(ProviderAccent(_samples), 2);
            dc.DrawLine(rule, new Point(X(hovered.UtcTicks), Top), new Point(X(hovered.UtcTicks), Y(0)));
            dc.DrawEllipse(strongTextBrush, stroke, At(hovered), 4, 4);
            DrawFloatingCallout(dc, hovered, strongTextBrush, textBrush, gridBrush);
            if (IsKeyboardFocused) Label(PointDescription, Left + 4, Top);
        }
    }

    private void DrawSeries(DrawingContext dc, IReadOnlyList<HistorySample> samples, Brush accentBrush, bool comparison)
    {
        if (samples.Count == 0) return;
        var accent = accentBrush is SolidColorBrush solid ? solid.Color : Color.FromRgb(16, 185, 129);
        var strokeBrush = comparison ? FrozenBrush(Color.FromArgb(220, accent.R, accent.G, accent.B)) : accentBrush;
        var pen = new Pen(strokeBrush, comparison ? 1.5 : 2);
        if (comparison) pen.DashStyle = DashStyles.Dash;
        var fill = new LinearGradientBrush(
            Color.FromArgb(comparison ? (byte)22 : (byte)54, accent.R, accent.G, accent.B),
            Color.FromArgb(0, accent.R, accent.G, accent.B), new Point(0, 0), new Point(0, 1));
        fill.Freeze();

        var segmentStart = 0;
        for (var i = 1; i <= samples.Count; i++)
        {
            var isGap = i < samples.Count && QuotaHistory.HasGap(samples[i - 1], samples[i]);
            if (i == samples.Count || isGap)
            {
                DrawSegment(dc, samples, segmentStart, i - 1, pen, fill);
                if (isGap) DrawGapMarker(dc, samples[i - 1], samples[i]);
                segmentStart = i;
            }

            if (i < samples.Count && !comparison && QuotaHistory.IsReset(samples[i - 1], samples[i]))
                DrawResetMarker(dc, samples[i - 1], samples[i]);
        }

        if (!comparison)
            dc.DrawEllipse(strokeBrush, null, At(samples[^1]), 3, 3);
    }

    private void DrawSegment(DrawingContext dc, IReadOnlyList<HistorySample> samples, int first, int last, Pen pen, Brush fill)
    {
        if (last < first) return;
        if (last == first)
        {
            dc.DrawEllipse(pen.Brush, null, At(samples[first]), 2, 2);
            return;
        }

        var area = new StreamGeometry();
        using (var geometry = area.Open())
        {
            geometry.BeginFigure(new Point(X(samples[first].UtcTicks), Y(0)), true, true);
            for (var i = first; i <= last; i++) geometry.LineTo(At(samples[i]), true, false);
            geometry.LineTo(new Point(X(samples[last].UtcTicks), Y(0)), true, false);
        }
        area.Freeze();
        dc.DrawGeometry(fill, null, area);

        for (var i = first + 1; i <= last; i++)
            dc.DrawLine(pen, At(samples[i - 1]), At(samples[i]));
    }

    private void DrawGapMarker(DrawingContext dc, HistorySample previous, HistorySample next)
    {
        var x = (X(previous.UtcTicks) + X(next.UtcTicks)) / 2;
        var gapBrush = GetValue(GapBrushProperty) as Brush ?? Brushes.DimGray;
        dc.DrawLine(new Pen(gapBrush, 1) { DashStyle = DashStyles.Dot }, new Point(x, Top), new Point(x, Top + PlotHeight));
    }

    private void DrawResetMarker(DrawingContext dc, HistorySample previous, HistorySample next)
    {
        var x = X(next.UtcTicks);
        var top = Math.Min(Y(previous.Remaining), Y(next.Remaining));
        var bottom = Math.Max(Y(previous.Remaining), Y(next.Remaining));
        var warningBrush = GetValue(WarningBrushProperty) as Brush ?? Brushes.Goldenrod;
        dc.DrawLine(new Pen(warningBrush, 1.25), new Point(x, top), new Point(x, bottom));

        var label = new FormattedText("↻ Reset", CultureInfo.CurrentCulture, FlowDirection.LeftToRight,
            new Typeface("Segoe UI Semibold"), 10, warningBrush, VisualTreeHelper.GetDpi(this).PixelsPerDip);
        var labelX = Math.Min(Left + PlotWidth - label.Width, x + 3);
        dc.DrawText(label, new Point(Math.Max(Left, labelX), Math.Max(Top, top - label.Height - 2)));
    }

    private void DrawFloatingCallout(DrawingContext dc, HistorySample point, Brush strongTextBrush,
        Brush secondaryTextBrush, Brush borderBrush)
    {
        var isReset = _selection > 0 && _selection < _samples.Count &&
            QuotaHistory.IsReset(_samples[_selection - 1], _samples[_selection]);
        var title = isReset ? "↻ Reset" : "Quota reading";
        var localTime = new DateTimeOffset(point.UtcTicks, TimeSpan.Zero).ToLocalTime();
        var details = $"{localTime:G} · {point.Remaining:0.##}%";
        var dip = VisualTreeHelper.GetDpi(this).PixelsPerDip;
        var typeface = new Typeface("Segoe UI");
        var titleText = new FormattedText(title, CultureInfo.CurrentCulture, FlowDirection.LeftToRight,
            new Typeface("Segoe UI Semibold"), 11, strongTextBrush, dip);
        var detailText = new FormattedText(details, CultureInfo.CurrentCulture, FlowDirection.LeftToRight,
            typeface, 10, secondaryTextBrush, dip);
        var width = Math.Max(titleText.Width, detailText.Width) + 16;
        var height = titleText.Height + detailText.Height + 14;
        var anchor = At(point);
        var x = anchor.X + 10;
        if (x + width > ActualWidth - 4) x = anchor.X - width - 10;
        x = Math.Clamp(x, 4, Math.Max(4, ActualWidth - width - 4));
        var y = anchor.Y - height - 8;
        if (y < 4) y = anchor.Y + 8;
        y = Math.Clamp(y, 4, Math.Max(4, ActualHeight - height - 4));
        var surface = GetValue(CalloutSurfaceBrushProperty) as Brush ?? Brushes.DarkSlateGray;
        dc.DrawRoundedRectangle(surface, new Pen(borderBrush, 1), new Rect(x, y, width, height), 6, 6);
        dc.DrawText(titleText, new Point(x + 8, y + 5));
        dc.DrawText(detailText, new Point(x + 8, y + 5 + titleText.Height));
    }

    private Brush ProviderAccent(IReadOnlyList<HistorySample> samples)
    {
        if (samples.Count == 0) return GetValue(CodexBrushProperty) as Brush ?? DefaultBrush;
        return HistoryCatalog.GetProvider(samples[0].Window) switch
        {
            HistoryProvider.Antigravity => GetValue(AntigravityBrushProperty) as Brush ?? DefaultBrush,
            HistoryProvider.Claude => GetValue(ClaudeBrushProperty) as Brush ?? DefaultBrush,
            HistoryProvider.Copilot => GetValue(CopilotBrushProperty) as Brush ?? DefaultBrush,
            HistoryProvider.Grok => GetValue(GrokBrushProperty) as Brush ?? DefaultBrush,
            _ => GetValue(CodexBrushProperty) as Brush ?? DefaultBrush
        };
    }

    private static DependencyProperty RegisterBrush(string name, Color fallback) =>
        DependencyProperty.Register(name, typeof(Brush), typeof(HistoryPlot),
            new FrameworkPropertyMetadata(FrozenBrush(fallback), FrameworkPropertyMetadataOptions.AffectsRender));

    private static Brush FrozenBrush(Color color)
    {
        var brush = new SolidColorBrush(color);
        brush.Freeze();
        return brush;
    }
}
