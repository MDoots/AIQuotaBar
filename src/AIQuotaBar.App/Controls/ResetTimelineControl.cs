namespace AIQuotaBar.App.Controls;

using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Input;
using System.Windows.Media;
using AIQuotaBar.Core.Analytics;
using AIQuotaBar.Core.Utils;

/// <summary>Draws scheduled quota resets over a 24-hour or 7-day horizon.</summary>
public sealed class ResetTimelineControl : FrameworkElement
{
    private const double LeftInset = 30, RightInset = 30, TrackY = 48, PinRadius = 4.5, LaneStep = 12, MinPinGap = 11;
    private static readonly DependencyProperty TextBrushProperty = RegisterBrush(nameof(TextBrushProperty));
    private static readonly DependencyProperty StrongBrushProperty = RegisterBrush(nameof(StrongBrushProperty));
    private static readonly DependencyProperty TrackBrushProperty = RegisterBrush(nameof(TrackBrushProperty));
    private static readonly DependencyProperty BorderBrushProperty = RegisterBrush(nameof(BorderBrushProperty));
    private static readonly DependencyProperty SurfaceBrushProperty = RegisterBrush(nameof(SurfaceBrushProperty));
    private static readonly DependencyProperty WarningBrushProperty = RegisterBrush(nameof(WarningBrushProperty));
    private static readonly DependencyProperty CodexBrushProperty = RegisterBrush(nameof(CodexBrushProperty));
    private static readonly DependencyProperty AntigravityBrushProperty = RegisterBrush(nameof(AntigravityBrushProperty));
    private static readonly DependencyProperty ClaudeBrushProperty = RegisterBrush(nameof(ClaudeBrushProperty));
    private static readonly DependencyProperty GrokBrushProperty = RegisterBrush(nameof(GrokBrushProperty));
    private static readonly DependencyProperty CopilotBrushProperty = RegisterBrush(nameof(CopilotBrushProperty));
    private MarkerPin[] _pins = [];
    private int _selected = -1;

    public static readonly DependencyProperty MarkersProperty = DependencyProperty.Register(
        nameof(Markers), typeof(IReadOnlyList<ResetTimelineMarker>), typeof(ResetTimelineControl),
        new FrameworkPropertyMetadata(Array.Empty<ResetTimelineMarker>(), FrameworkPropertyMetadataOptions.AffectsRender, OnLayoutChanged));
    public static readonly DependencyProperty HorizonProperty = DependencyProperty.Register(
        nameof(Horizon), typeof(TimelineHorizon), typeof(ResetTimelineControl),
        new FrameworkPropertyMetadata(TimelineHorizon.Hours24, FrameworkPropertyMetadataOptions.AffectsRender, OnLayoutChanged));
    public static readonly DependencyProperty ReferenceTimeProperty = DependencyProperty.Register(
        nameof(ReferenceTime), typeof(DateTimeOffset), typeof(ResetTimelineControl),
        new FrameworkPropertyMetadata(default(DateTimeOffset), FrameworkPropertyMetadataOptions.AffectsRender));

    /// <summary>Markers produced by ResetTimelineBuilder.</summary>
    public IReadOnlyList<ResetTimelineMarker> Markers
    {
        get => (IReadOnlyList<ResetTimelineMarker>)GetValue(MarkersProperty);
        set => SetValue(MarkersProperty, value ?? Array.Empty<ResetTimelineMarker>());
    }
    /// <summary>Horizon used for tick labels and the empty-state message.</summary>
    public TimelineHorizon Horizon
    {
        get => (TimelineHorizon)GetValue(HorizonProperty);
        set => SetValue(HorizonProperty, value);
    }
    /// <summary>Clock time used in countdowns, supplied by the view model for deterministic previews.</summary>
    public DateTimeOffset ReferenceTime
    {
        get => (DateTimeOffset)GetValue(ReferenceTimeProperty);
        set => SetValue(ReferenceTimeProperty, value);
    }

    public ResetTimelineControl()
    {
        MinHeight = 84;
        Focusable = true;
        SetResourceReference(TextBrushProperty, "TextSecondaryBrush");
        SetResourceReference(StrongBrushProperty, "TextStrongBrush");
        SetResourceReference(TrackBrushProperty, "BorderStrongBrush");
        SetResourceReference(BorderBrushProperty, "BorderSubtleBrush");
        SetResourceReference(SurfaceBrushProperty, "SurfaceCardBrush");
        SetResourceReference(WarningBrushProperty, "StatusWarningBrush");
        SetResourceReference(CodexBrushProperty, "ProviderCodexBrush");
        SetResourceReference(AntigravityBrushProperty, "ProviderAntigravityBrush");
        SetResourceReference(ClaudeBrushProperty, "ProviderClaudeCodeBrush");
        SetResourceReference(GrokBrushProperty, "ProviderGrokBuildBrush");
        SetResourceReference(CopilotBrushProperty, "ProviderGitHubCopilotBrush");
        AutomationProperties.SetName(this, "Quota reset timeline");
        AutomationProperties.SetHelpText(this, "Use Left and Right to inspect resets. Use Home and End for the first and last reset.");
    }

    protected override void OnRender(DrawingContext dc)
    {
        base.OnRender(dc);
        dc.DrawRectangle(Brushes.Transparent, null, new Rect(RenderSize));
        var dip = VisualTreeHelper.GetDpi(this).PixelsPerDip;
        var text = Brush(TextBrushProperty);
        if (Markers.Count == 0)
        {
            var emptyMessage = Horizon == TimelineHorizon.Hours24
                ? "No scheduled resets in the next 24 hours."
                : "No scheduled resets in the next 7 days.";
            Text(dc, emptyMessage, new Point(LeftInset, 31), text, 12, dip);
            return;
        }
        var width = Math.Max(0, ActualWidth - LeftInset - RightInset);
        var track = Brush(TrackBrushProperty);
        dc.DrawLine(new Pen(track, 1.5), new Point(LeftInset, TrackY), new Point(LeftInset + width, TrackY));
        var labels = Horizon == TimelineHorizon.Hours24
            ? new[] { "Now", "+6h", "+12h", "+18h", "+24h" }
            : new[] { "Now", "+2d", "+4d", "+6d", "+7d" };
        var tickFractions = Horizon == TimelineHorizon.Hours24
            ? new[] { 0d, 0.25d, 0.5d, 0.75d, 1d }
            : new[] { 0d, 2d / 7d, 4d / 7d, 6d / 7d, 1d };
        for (var i = 0; i < labels.Length; i++)
        {
            var x = LeftInset + width * tickFractions[i];
            dc.DrawLine(new Pen(track, 1), new Point(x, TrackY - 3), new Point(x, TrackY + 4));
            Text(dc, labels[i], new Point(x, TrackY + 10), text, 10, dip, i == labels.Length - 1);
        }
        LayoutPins(width);
        for (var i = 0; i < _pins.Length; i++)
        {
            var pin = _pins[i];
            if (_pins.Take(i).Any(previous => SameSlot(previous, pin)))
            {
                continue;
            }
            var selectedInGroup = _pins.Select((item, index) => (item, index))
                .Any(item => item.index == _selected && SameSlot(item.item, pin));
            var centre = new Point(pin.X, TrackY - 8 - pin.Lane * LaneStep);
            var accent = Brush(pin.Marker.Kind == TimelineMarkerKind.BankedResetExpiry ? WarningBrushProperty : ProviderBrush(pin.Marker.ProviderId));
            dc.DrawLine(new Pen(accent, 1), new Point(pin.ActualX, TrackY - 1), new Point(centre.X, centre.Y + PinRadius));
            if (pin.Marker.Kind == TimelineMarkerKind.BankedResetExpiry)
            {
                var diamond = new StreamGeometry();
                using (var path = diamond.Open())
                {
                    path.BeginFigure(new Point(centre.X, centre.Y - PinRadius), true, true);
                    path.LineTo(new Point(centre.X + PinRadius, centre.Y), true, false);
                    path.LineTo(new Point(centre.X, centre.Y + PinRadius), true, false);
                    path.LineTo(new Point(centre.X - PinRadius, centre.Y), true, false);
                }
                diamond.Freeze();
                dc.DrawGeometry(accent, new Pen(Brush(StrongBrushProperty), 1), diamond);
                if (pin.StackCount > 1)
                {
                    Text(dc, pin.StackCount.ToString(CultureInfo.CurrentCulture), new Point(centre.X, centre.Y - 4), Brush(StrongBrushProperty), 8, dip, center: true);
                }
            }
            else if (pin.StackCount > 1)
            {
                dc.DrawEllipse(Brush(SurfaceBrushProperty), new Pen(accent, selectedInGroup ? 2 : 1.5), centre, PinRadius + 2, PinRadius + 2);
                Text(dc, pin.StackCount.ToString(CultureInfo.CurrentCulture), new Point(centre.X, centre.Y - 4), Brush(StrongBrushProperty), 8, dip, center: true);
            }
            else
            {
                dc.DrawEllipse(accent, new Pen(Brush(StrongBrushProperty), selectedInGroup ? 2 : 1), centre, PinRadius, PinRadius);
                if (pin.Marker.IsUrgent) dc.DrawEllipse(null, new Pen(accent, 1), centre, PinRadius + 2, PinRadius + 2);
            }
            if (selectedInGroup) dc.DrawEllipse(null, new Pen(Brush(WarningBrushProperty), 1.5), centre, PinRadius + 4, PinRadius + 4);
        }
        if (_selected >= 0 && _selected < _pins.Length) DrawCallout(dc, _pins[_selected], dip);
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        var next = HitTest(e.GetPosition(this));
        if (next == _selected) return;
        _selected = next;
        ToolTip = next >= 0
            ? Describe(_pins[next].Marker) + (_pins[next].StackCount > 1 ? $" · {_pins[next].StackCount} nearby markers; use arrow keys to inspect" : string.Empty)
            : null;
        if (next >= 0) AutomationProperties.SetHelpText(this, ToolTip?.ToString());
        InvalidateVisual();
    }
    protected override void OnMouseLeave(MouseEventArgs e)
    {
        base.OnMouseLeave(e);
        if (IsKeyboardFocused) return;

        _selected = -1;
        ToolTip = null;
        InvalidateVisual();
    }
    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (Markers.Count == 0 || e.Key is not (Key.Left or Key.Right or Key.Home or Key.End)) return;
        LayoutPins(Math.Max(0, ActualWidth - LeftInset - RightInset));
        _selected = e.Key switch
        {
            Key.Home => 0, Key.End => _pins.Length - 1,
            Key.Left => Math.Max(0, _selected < 0 ? 0 : _selected - 1),
            _ => Math.Min(_pins.Length - 1, _selected < 0 ? 0 : _selected + 1)
        };
        ToolTip = Describe(_pins[_selected].Marker);
        AutomationProperties.SetHelpText(this, ToolTip.ToString());
        InvalidateVisual();
        e.Handled = true;
    }

    private void LayoutPins(double width)
    {
        if (_pins.Length == Markers.Count && _pins.Length > 0 && Math.Abs(_pins[0].Width - width) < 0.5)
        {
            return;
        }

        var ordered = Markers
            .OrderBy(marker => Math.Clamp(marker.PositionFraction, 0, 1))
            .ThenBy(marker => marker.At)
            .ThenBy(marker => marker.ProviderId, StringComparer.Ordinal)
            .ToArray();
        var laneXs = new[] { new List<double>(), new List<double>(), new List<double>() };
        _pins = new MarkerPin[ordered.Length];

        for (var i = 0; i < ordered.Length; i++)
        {
            var actualX = LeftInset + Math.Clamp(ordered[i].PositionFraction, 0, 1) * width;
            var chosenLane = -1;
            var chosenX = actualX;
            var maxSteps = (int)Math.Ceiling(width / MinPinGap);

            // Search nearest visual slots first, checking every lane at each offset.
            for (var step = 0; step <= maxSteps && chosenLane < 0; step++)
            {
                var offsets = step == 0 ? new[] { 0d } : new[] { -step * MinPinGap, step * MinPinGap };
                foreach (var offset in offsets)
                {
                    var candidateX = actualX + offset;
                    if (candidateX < LeftInset || candidateX > LeftInset + width)
                    {
                        continue;
                    }

                    for (var lane = 0; lane < laneXs.Length; lane++)
                    {
                        if (laneXs[lane].All(existingX => Math.Abs(existingX - candidateX) >= MinPinGap))
                        {
                            chosenLane = lane;
                            chosenX = candidateX;
                            break;
                        }
                    }

                    if (chosenLane >= 0)
                    {
                        break;
                    }
                }
            }

            var stackCount = 1;
            if (chosenLane < 0)
            {
                // No distinct slot remains. Group this marker with the nearest occupied slot.
                var occupied = _pins.Take(i);
                var nearest = occupied.MinBy(pin => Math.Abs(pin.X - actualX))!;
                chosenLane = nearest.Lane;
                chosenX = nearest.X;
                stackCount = 1 + occupied.Count(pin => SameSlot(pin, chosenLane, chosenX));

                for (var previous = 0; previous < i; previous++)
                {
                    if (SameSlot(_pins[previous], chosenLane, chosenX))
                    {
                        _pins[previous] = _pins[previous] with { StackCount = stackCount };
                    }
                }
            }
            else
            {
                laneXs[chosenLane].Add(chosenX);
            }

            _pins[i] = new MarkerPin(ordered[i], chosenX, actualX, chosenLane, width, stackCount);
        }

        if (_selected >= _pins.Length)
        {
            _selected = -1;
        }
    }

    private static bool SameSlot(MarkerPin pin, int lane, double x) =>
        pin.Lane == lane && Math.Abs(pin.X - x) < 0.5;

    private static bool SameSlot(MarkerPin first, MarkerPin second) =>
        SameSlot(first, second.Lane, second.X);
    private int HitTest(Point point)
    {
        var best = -1;
        var nearest = 13d;
        for (var i = 0; i < _pins.Length; i++)
        {
            var dx = _pins[i].X - point.X;
            var dy = TrackY - 8 - _pins[i].Lane * LaneStep - point.Y;
            var distance = Math.Sqrt(dx * dx + dy * dy);
            if (distance < nearest)
            {
                best = i;
                nearest = distance;
            }
        }
        return best;
    }
    private void DrawCallout(DrawingContext dc, MarkerPin pin, double dip)
    {
        var title = new FormattedText(pin.Marker.ProviderName, CultureInfo.CurrentCulture, FlowDirection.LeftToRight, new Typeface("Segoe UI Semibold"), 11, Brush(StrongBrushProperty), dip);
        var detail = new FormattedText(Describe(pin.Marker), CultureInfo.CurrentCulture, FlowDirection.LeftToRight, new Typeface("Segoe UI"), 10, Brush(TextBrushProperty), dip)
        { MaxTextWidth = Math.Max(1, ActualWidth - 24), Trimming = TextTrimming.CharacterEllipsis };
        var width = Math.Min(Math.Max(title.Width, detail.Width) + 16, Math.Max(120, ActualWidth - 8));
        var height = title.Height + detail.Height + 12;
        var x = Math.Clamp(pin.X - width / 2, 4, Math.Max(4, ActualWidth - width - 4));
        var y = Math.Max(4, TrackY - 8 - pin.Lane * LaneStep - height - 10);
        dc.DrawRoundedRectangle(Brush(SurfaceBrushProperty), new Pen(Brush(BorderBrushProperty), 1), new Rect(x, y, width, height), 5, 5);
        dc.DrawText(title, new Point(x + 8, y + 4));
        dc.DrawText(detail, new Point(x + 8, y + 4 + title.Height));
    }
    private string Describe(ResetTimelineMarker marker)
    {
        var kind = marker.Kind == TimelineMarkerKind.BankedResetExpiry ? "expires" : "resets";
        var left = marker.RemainingPercent is { } p && double.IsFinite(p) ? $" · {Math.Clamp(p, 0, 100):0.#}% left" : string.Empty;
        var now = ReferenceTime == default ? DateTimeOffset.Now : ReferenceTime;
        return $"{marker.ProviderName} · {marker.Label} {kind} at {marker.At.ToLocalTime():HH:mm} (in {CountdownFormatter.FormatDuration(marker.At - now)}){left}";
    }

    private void Text(DrawingContext dc, string value, Point point, Brush brush, double size, double dip, bool right = false, bool center = false)
    {
        var formatted = new FormattedText(value, CultureInfo.CurrentCulture, FlowDirection.LeftToRight,
            new Typeface("Segoe UI"), size, brush, dip);
        var x = center ? point.X - formatted.Width / 2 : right ? point.X - formatted.Width : point.X;
        dc.DrawText(formatted, new Point(x, point.Y));
    }
    private DependencyProperty ProviderBrush(string id) => id.ToLowerInvariant() switch
    {
        "antigravity" => AntigravityBrushProperty, "claude" or "claude-code" => ClaudeBrushProperty,
        "grok" or "grok-build" => GrokBrushProperty, "copilot" or "github-copilot" => CopilotBrushProperty,
        _ => CodexBrushProperty
    };
    private Brush Brush(DependencyProperty property) => GetValue(property) as Brush ?? SystemColors.ControlTextBrush;
    private static DependencyProperty RegisterBrush(string name) => DependencyProperty.Register(name, typeof(Brush), typeof(ResetTimelineControl), new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));
    private static void OnLayoutChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        var control = (ResetTimelineControl)d;
        control._pins = [];
        control.InvalidateVisual();
    }
    private sealed record MarkerPin(ResetTimelineMarker Marker, double X, double ActualX, int Lane, double Width, int StackCount);
}
