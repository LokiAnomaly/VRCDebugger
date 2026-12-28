using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

namespace VRCDebugger.Desktop;

/// <summary>One line of a graph. Points are (seconds relative to now, value), oldest first.</summary>
public sealed record GraphSeries(IReadOnlyList<(double T, double V)> Points, IBrush Brush, double Thickness = 1.8);

/// <summary>A small line graph drawn directly, so that no charting library is needed.</summary>
public sealed class GraphView : Control
{
    private IReadOnlyList<GraphSeries> _series = [];
    private double[] _guides = [];
    private double _seconds = 20;
    private double? _min, _max, _cursor;

    public GraphView()
    {
        Height = 120;
        ClipToBounds = true;
    }

    /// <param name="guides">Values to mark with a dashed line, such as thresholds.</param>
    /// <param name="min">Fixed bottom of the scale, or null to follow the data.</param>
    /// <param name="max">Fixed top of the scale, or null to follow the data.</param>
    /// <param name="cursor">Time to mark while looking through a frozen recording.</param>
    public void Show(IReadOnlyList<GraphSeries> series, double seconds, double[]? guides = null,
        double? min = null, double? max = null, double? cursor = null)
    {
        (_series, _seconds, _guides, _min, _max, _cursor) = (series, Math.Max(1, seconds), guides ?? [], min, max, cursor);
        InvalidateVisual();
    }

    public override void Render(DrawingContext dc)
    {
        double width = Bounds.Width, height = Bounds.Height;
        if (width < 60 || height < 30) return;
        var text = Brushes.Gray;
        var grid = new SolidColorBrush(Color.FromArgb(60, 128, 128, 128));
        var guidePen = new Pen(new SolidColorBrush(Color.FromArgb(170, 231, 76, 60)), 1, DashStyle.Dash);

        double low = double.MaxValue, high = double.MinValue;
        foreach (var s in _series)
            foreach (var (_, v) in s.Points)
                if (double.IsFinite(v)) { low = Math.Min(low, v); high = Math.Max(high, v); }
        if (low > high) (low, high) = (0, 1);
        low = _min ?? Math.Min(0, low);
        high = _max ?? Math.Max(high, low + 1) * (high > 0 ? 1.08 : 1);

        const double left = 48;
        var area = new Rect(left, 6, width - left - 4, height - 20);
        double X(double t) => area.Right + t / _seconds * area.Width;
        double Y(double v) => area.Bottom - (v - low) / (high - low) * area.Height;

        for (var i = 0; i <= 2; i++)
        {
            var value = low + (high - low) * i / 2;
            dc.DrawLine(new Pen(grid, 1), new Point(area.Left, Y(value)), new Point(area.Right, Y(value)));
            var label = Label(value.ToString(Math.Abs(high) < 10 ? "0.##" : "0", CultureInfo.CurrentCulture), text);
            dc.DrawText(label, new Point(left - label.Width - 6, Y(value) - label.Height / 2));
        }
        dc.DrawText(Label($"-{_seconds:0} s", text), new Point(area.Left, area.Bottom + 1));
        var now = Label("now", text);
        dc.DrawText(now, new Point(area.Right - now.Width, area.Bottom + 1));

        var clip = dc.PushClip(new Rect(area.Left, 0, area.Width, height));
        foreach (var guide in _guides)
            if (guide >= low && guide <= high)
                dc.DrawLine(guidePen, new Point(area.Left, Y(guide)), new Point(area.Right, Y(guide)));
        foreach (var s in _series)
        {
            var geometry = new StreamGeometry();
            using (var path = geometry.Open())
            {
                var open = false;
                foreach (var (t, v) in s.Points)
                {
                    if (!double.IsFinite(v))
                    {
                        if (open) path.EndFigure(false);
                        open = false;
                        continue;
                    }
                    var point = new Point(X(t), Y(Math.Clamp(v, low, high)));
                    if (open) path.LineTo(point);
                    else path.BeginFigure(point, false);
                    open = true;
                }
                if (open) path.EndFigure(false);
            }
            dc.DrawGeometry(null, new Pen(s.Brush, s.Thickness, lineJoin: PenLineJoin.Round), geometry);
        }
        if (_cursor is { } c)
        {
            // Solid: DashStyle.Dot has zero-length dashes, which flat line caps do not draw at all.
            dc.DrawLine(new Pen(text, 1.5), new Point(X(c), area.Top), new Point(X(c), area.Bottom));
            // A dot on each line, at the value it had then.
            foreach (var s in _series)
                for (var i = s.Points.Count - 1; i >= 0; i--)
                {
                    var (t, v) = s.Points[i];
                    if (t > c) continue;
                    if (double.IsFinite(v)) dc.DrawEllipse(s.Brush, null, new Point(X(c), Y(Math.Clamp(v, low, high))), 3.5, 3.5);
                    break;
                }
        }
        clip.Dispose();
    }

    private static FormattedText Label(string value, IBrush brush) => new(value, CultureInfo.CurrentCulture,
        FlowDirection.LeftToRight, new Typeface("Segoe UI"), 11, brush);
}
