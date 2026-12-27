using System.Globalization;

namespace VRCDebugger.Logic;

/// <summary>Writes every frame to a CSV file, for looking at in a spreadsheet afterwards.</summary>
public sealed class CsvRecorder : IDisposable
{
    public const string Header =
        "seconds,x,y,z,speed_reported,speed_calculated,speed_kmh,delta,delta_percent,class,g,g_raw,g_class,elpe,curvature";

    private readonly StreamWriter _writer;
    private double? _first;
    public string Path { get; }
    public long Rows { get; private set; }

    public CsvRecorder(string path)
    {
        Path = path;
        _writer = new StreamWriter(path);
        _writer.WriteLine(Header);
    }

    public void Write(MotionFrame f)
    {
        _first ??= f.Time;
        static string N(double? v) => v?.ToString("0.#####", CultureInfo.InvariantCulture) ?? "";
        _writer.WriteLine(string.Join(',', N(f.Time - _first), N(f.X), N(f.Y), N(f.Z), N(f.Reported), N(f.Calculated),
            N(f.Kmh), N(f.DeltaAbs), N(f.DeltaPercent), f.Class, N(f.G), N(f.GRaw), f.GClass, N(f.Elpe.Score),
            N(f.Curvature)));
        Rows++;
    }

    public void Dispose() => _writer.Dispose();
}
