using VRCDebugger.Storage;

namespace VRCDebugger.Logic;

/// <summary>Writes speeds (given in units, so metres, per second) in the units chosen in the settings.</summary>
public static class SpeedUnits
{
    /// <summary>A mile is exactly 1609.344 metres.</summary>
    public const double UnityToMph = 3600 / 1609.344;

    public static string Text(DebuggerConfig config, double metresPerSecond, string format = "0.#", string separator = "   ")
    {
        var parts = new List<string>(3);
        if (config.ShowKmh) parts.Add($"{(metresPerSecond * Analysis.UnityToKmh).ToString(format)} km/h");
        if (config.ShowMetresPerSecond) parts.Add($"{metresPerSecond.ToString(format)} m/s");
        if (config.ShowMph) parts.Add($"{(metresPerSecond * UnityToMph).ToString(format)} mph");
        return string.Join(separator, parts);
    }

    /// <summary>The one unit for graphs and big numbers: the first chosen of km/h, m/s, mph.</summary>
    public static (double Factor, string Name) Graph(DebuggerConfig config) =>
        config.ShowKmh ? (Analysis.UnityToKmh, "km/h")
        : config.ShowMetresPerSecond ? (1, "m/s") : (UnityToMph, "mph");
}
