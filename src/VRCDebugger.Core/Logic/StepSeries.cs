namespace VRCDebugger.Logic;

/// <summary>Turns received values into the points of a graph.</summary>
public static class StepSeries
{
    /// <summary>
    /// A value holds until the next one arrives, so the line is drawn as steps. Times in the result are
    /// seconds relative to <paramref name="now"/>. Long recordings are thinned to the first, lowest, highest
    /// and last point of each of <paramref name="buckets"/> slices, so that short spikes stay visible.
    /// </summary>
    public static List<(double T, double V)> Build(IEnumerable<ParameterSample> samples, double now,
        double seconds, int buckets = 1000)
    {
        var points = new List<(double T, double V)>();
        double? held = null;
        foreach (var sample in samples)
        {
            var t = sample.Time - now;
            if (t < -seconds) { held = sample.Value; continue; }
            if (held is { } before)
            {
                if (points.Count == 0) points.Add((-seconds, before));
                points.Add((t, before));
            }
            points.Add((t, sample.Value));
            held = sample.Value;
        }
        if (held is { } last)
        {
            if (points.Count == 0) points.Add((-seconds, last));
            points.Add((0, last));
        }
        return points.Count > buckets * 4 ? Thin(points, seconds / buckets) : points;
    }

    private static List<(double T, double V)> Thin(List<(double T, double V)> points, double width)
    {
        var result = new List<(double T, double V)>();
        for (int start = 0, end; start < points.Count; start = end)
        {
            var slice = Math.Floor(points[start].T / width);
            int low = start, high = start;
            for (end = start + 1; end < points.Count && Math.Floor(points[end].T / width) == slice; end++)
            {
                if (points[end].V < points[low].V) low = end;
                if (points[end].V > points[high].V) high = end;
            }
            foreach (var i in new[] { start, Math.Min(low, high), Math.Max(low, high), end - 1 }.Distinct())
                result.Add(points[i]);
        }
        return result;
    }
}
