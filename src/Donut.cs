using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;

namespace SystemCleanup;

/// <summary>A ring with the share of each category on one drive. A segment's tooltip lists its files.</summary>
public sealed class Donut : Canvas
{
    private const double Thickness = 18, HoverThickness = 24, Gap = 2;
    /// <summary>Small shares are never drawn thinner than this, or the mouse could not hit them.</summary>
    private const double MinSweep = 6;

    public static readonly DependencyProperty RowsProperty = DependencyProperty.Register(
        nameof(Rows), typeof(IReadOnlyList<Row>), typeof(Donut),
        new PropertyMetadata(null, (d, _) => ((Donut)d).Draw()));

    public IReadOnlyList<Row>? Rows
    {
        get => (IReadOnlyList<Row>?)GetValue(RowsProperty);
        set => SetValue(RowsProperty, value);
    }

    private void Draw()
    {
        Children.Clear();
        if (Rows is not { Count: > 0 } rows) return;

        var radius = (Width - HoverThickness) / 2;
        var center = new Point(Width / 2, Height / 2);
        if (rows.Count == 1)
        {
            Add(rows[0], new EllipseGeometry(center, radius, radius));
            return;
        }

        var total = (double)rows.Sum(r => r.Scan.Size);
        var sweeps = rows.Select(r => Math.Max(MinSweep, r.Scan.Size / total * 360)).ToList();
        var scale = 360 / sweeps.Sum();
        var gap = Gap / radius * 180 / Math.PI;
        double angle = -90;
        for (var i = 0; i < rows.Count; i++)
        {
            var sweep = sweeps[i] * scale;
            var figure = new PathFigure { StartPoint = At(center, radius, angle + gap / 2) };
            figure.Segments.Add(new ArcSegment(At(center, radius, angle + sweep - gap / 2), new Size(radius, radius),
                0, sweep - gap > 180, SweepDirection.Clockwise, isStroked: true));
            Add(rows[i], new PathGeometry([figure]));
            angle += sweep;
        }
    }

    private void Add(Row row, Geometry geometry)
    {
        var path = new Path { Data = geometry, Stroke = row.Swatch, StrokeThickness = Thickness, ToolTip = row };
        path.MouseEnter += (_, _) => path.StrokeThickness = HoverThickness;
        path.MouseLeave += (_, _) => path.StrokeThickness = Thickness;
        ToolTipService.SetInitialShowDelay(path, 100);
        ToolTipService.SetShowDuration(path, 60_000);
        Children.Add(path);
    }

    private static Point At(Point center, double radius, double degrees)
    {
        var radians = degrees * Math.PI / 180;
        return new(center.X + radius * Math.Cos(radians), center.Y + radius * Math.Sin(radians));
    }
}
