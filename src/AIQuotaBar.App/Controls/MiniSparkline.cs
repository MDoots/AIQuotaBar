namespace AIQuotaBar.App.Controls;

using System.Windows;
using System.Windows.Media;

public sealed class MiniSparkline : FrameworkElement
{
    public static readonly DependencyProperty PointsProperty = DependencyProperty.Register(nameof(Points),
        typeof(PointCollection), typeof(MiniSparkline), new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty StrokeProperty = DependencyProperty.Register(nameof(Stroke),
        typeof(Brush), typeof(MiniSparkline), new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    public PointCollection? Points { get => (PointCollection?)GetValue(PointsProperty); set => SetValue(PointsProperty, value); }
    public Brush? Stroke { get => (Brush?)GetValue(StrokeProperty); set => SetValue(StrokeProperty, value); }

    protected override void OnRender(DrawingContext drawing)
    {
        base.OnRender(drawing);
        if (Points is not { Count: >= 2 } points || Stroke == null || ActualWidth < 2 || ActualHeight < 2) return;
        Point Map(Point point) => new(1 + point.X * (ActualWidth - 2), 1 + (1 - point.Y) * (ActualHeight - 2));
        var fill = new StreamGeometry();
        using (var path = fill.Open())
        {
            path.BeginFigure(new Point(Map(points[0]).X, ActualHeight), true, true);
            foreach (var point in points) path.LineTo(Map(point), false, false);
            path.LineTo(new Point(Map(points[^1]).X, ActualHeight), false, false);
        }
        drawing.PushOpacity(0.16);
        drawing.DrawGeometry(Stroke, null, fill);
        drawing.Pop();
        var pen = new Pen(Stroke, 1.4);
        for (int i = 1; i < points.Count; i++) drawing.DrawLine(pen, Map(points[i - 1]), Map(points[i]));
    }
}
