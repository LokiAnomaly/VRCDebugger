using VRCDebugger.Storage;

namespace VRCDebugger.Logic;

/// <summary>Writes speeds (given in units, so metres, per second) in the units chosen in the settings.</summary>
public static class SpeedUnits
{
    public static string Text(DebuggerConfig config, double metresPerSecond, string format = "0.#", string separator = "   ")
    {
        var kmh = $"{(metresPerSecond * Analysis.UnityToKmh).ToString(format)} km/h";
        var ms = $"{metresPerSecond.ToString(format)} m/s";
        return !config.ShowMetresPerSecond ? kmh : !config.ShowKmh ? ms : kmh + separator + ms;
    }

    /// <summary>The one unit for graphs: km/h unless only m/s is chosen.</summary>
    public static (double Factor, string Name) Graph(DebuggerConfig config) =>
        config.ShowKmh ? (Analysis.UnityToKmh, "km/h") : (1, "m/s");
}
