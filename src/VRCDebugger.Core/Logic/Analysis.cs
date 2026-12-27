namespace VRCDebugger.Logic;

public enum FrameClass { Ok, Warn, Error, Invalid, OutOfPhysics, Teleport, UnitMismatch }
public enum GClass { Ok, Spike, NonPhysical }
public enum CurveClass { StraightOrGentle, ModerateTurn, AggressiveTurn, ExtremeManeuver, EngineBreakingTurn }

/// <summary>The six weighted parts of the engine-limit score, each 0 to 1.</summary>
public readonly record struct ElpeParts(double Velocity, double Delta, double G, double Teleport, double Unit, double Noise)
{
    public double Score => Math.Clamp(
        0.25 * Velocity + 0.25 * Delta + 0.15 * G + 0.15 * Teleport + 0.10 * Unit + 0.10 * Noise, 0, 1);
}

/// <summary>The checks of the original Python debugger.</summary>
public static class Analysis
{
    public const double UnityToKmh = 3.6;
    public const double StandardGravity = 9.80665;
    public const double MaxReasonableSpeed = 2778.0; // about 10 000 km/h
    public const double HumanG = 100, SimulationG = 1000;
    private const double NoiseCeiling = 50; // u/s²

    public static FrameClass Classify(double? reported, double? calculated, double? deltaPercent,
        double? x, double? y, double? z, bool teleport, double warnPercent = 2, double errorPercent = 10)
    {
        foreach (var v in new[] { x, y, z, reported })
            if (v is { } value && !double.IsFinite(value)) return FrameClass.Invalid;
        if ((calculated ?? reported) is > MaxReasonableSpeed) return FrameClass.OutOfPhysics;
        if (deltaPercent is > 50) return FrameClass.UnitMismatch;
        if (teleport && deltaPercent is { } t && t > errorPercent) return FrameClass.Teleport;
        if (deltaPercent >= errorPercent) return FrameClass.Error;
        if (deltaPercent >= warnPercent) return FrameClass.Warn;
        return FrameClass.Ok;
    }

    public static GClass ClassifyG(double g) =>
        g > SimulationG ? GClass.NonPhysical : g > HumanG ? GClass.Spike : GClass.Ok;

    /// <summary>Engine-limit proximity estimator.</summary>
    public static ElpeParts Elpe(double? calculated, double? deltaPercent, double g, FrameClass frame,
        double acceleration, double maxSpeed, double errorPercent = 10) => new(
        calculated is { } m && maxSpeed > 1e-9 ? Math.Clamp(m / maxSpeed, 0, 1) : 0,
        deltaPercent is { } d ? Math.Clamp(d / errorPercent, 0, 1) : 0,
        Math.Clamp(g / SimulationG, 0, 1),
        frame == FrameClass.Teleport ? 1 : frame is FrameClass.Error or FrameClass.OutOfPhysics ? 0.5 : 0,
        frame == FrameClass.UnitMismatch ? 1 : 0,
        Math.Clamp(Math.Abs(acceleration) / NoiseCeiling, 0, 1));

    public static string ElpeLabel(double score) =>
        score < 0.30 ? "Stable" : score < 0.60 ? "Approaching" : score < 0.85 ? "High stress" : "At engine limit";

    /// <summary>
    /// How quickly the direction of travel turns, independent of speed: |Δ direction| / (speed · time).
    /// Null if it cannot be told (standing still, or no time between the two).
    /// </summary>
    public static double? Curvature((double X, double Y, double Z) previous, (double X, double Y, double Z) current, double seconds)
    {
        static double Length((double X, double Y, double Z) v) => Math.Sqrt(v.X * v.X + v.Y * v.Y + v.Z * v.Z);
        var speed = Length(current);
        var before = Length(previous);
        if (seconds < 1e-6 || speed < 1e-4 || before < 1e-8) return null;
        var turned = Length((current.X / speed - previous.X / before, current.Y / speed - previous.Y / before,
            current.Z / speed - previous.Z / before));
        return turned / (speed * seconds);
    }

    public static CurveClass ClassifyCurvature(double k) => k switch
    {
        < 0.05 => CurveClass.StraightOrGentle,
        < 0.15 => CurveClass.ModerateTurn,
        < 0.30 => CurveClass.AggressiveTurn,
        < 0.60 => CurveClass.ExtremeManeuver,
        _ => CurveClass.EngineBreakingTurn,
    };
}
