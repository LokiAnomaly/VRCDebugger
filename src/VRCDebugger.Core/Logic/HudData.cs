using System.Text.Json;
using System.Text.Json.Serialization;
using VRCDebugger.Storage;

namespace VRCDebugger.Logic;

/// <summary>What the HUD shows, sent from the main program to the HUD process as one line of JSON.</summary>
public sealed record HudData
{
    /// <summary>Units per second, or null before anything has arrived.</summary>
    public double? Speed { get; init; }
    public double G { get; init; }
    public double Vertical { get; init; }
    public double Airtime { get; init; }
    public double PeakKmh { get; init; }
    public double PeakG { get; init; }
    public bool ShowKmh { get; init; }
    public bool ShowMetresPerSecond { get; init; }
    public bool ShowMph { get; init; }

    // VRChat can report NaN or infinity, which plain JSON cannot hold.
    private static readonly JsonSerializerOptions Options =
        new() { NumberHandling = JsonNumberHandling.AllowNamedFloatingPointLiterals };

    public static HudData From(MotionMonitor motion) => new()
    {
        Speed = motion.Latest?.Speed, G = motion.Latest?.G ?? 0, Vertical = motion.Latest?.Vertical ?? 0,
        Airtime = motion.Airtime, PeakKmh = motion.PeakKmh, PeakG = motion.PeakG,
        ShowKmh = motion.Config.ShowKmh, ShowMetresPerSecond = motion.Config.ShowMetresPerSecond,
        ShowMph = motion.Config.ShowMph,
    };

    /// <summary>The chosen units, for <see cref="SpeedUnits"/>.</summary>
    public DebuggerConfig Units() =>
        new() { ShowKmh = ShowKmh, ShowMetresPerSecond = ShowMetresPerSecond, ShowMph = ShowMph };

    public string ToLine() => JsonSerializer.Serialize(this, Options);

    public static HudData? Parse(string line)
    {
        try { return JsonSerializer.Deserialize<HudData>(line, Options); }
        catch (JsonException) { return null; }
    }
}
