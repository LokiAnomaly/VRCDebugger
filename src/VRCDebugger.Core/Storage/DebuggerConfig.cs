using System.Net;

namespace VRCDebugger.Storage;

public sealed class DebuggerConfig
{
    public string ReceiveAddress { get; set; } = "127.0.0.1";
    /// <summary>9006 as in the original debugger, for use behind an OSC router. VRChat itself sends to 9001.</summary>
    public int ReceivePort { get; set; } = 9006;
    public double DeltaWarnPercent { get; set; } = 2;
    public double DeltaErrorPercent { get; set; } = 10;
    /// <summary>A jump in speed (units per second) between two frames that counts as a teleport.</summary>
    public double TeleportThreshold { get; set; } = 500;
    public int HistorySeconds { get; set; } = 20;
    /// <summary>Units speeds are shown in; at least one.</summary>
    public bool ShowKmh { get; set; } = true;
    public bool ShowMetresPerSecond { get; set; }
    public bool ShowMph { get; set; }
    /// <summary>Parameters left out of the list, see <see cref="Logic.NamePatterns"/>.</summary>
    public string HiddenParameters { get; set; } = "";

    /// <summary>Pop-ups in the headset. Only the wearer sees them.</summary>
    public bool XsOverlayEnabled { get; set; }
    public bool OvrToolkitEnabled { get; set; }
    public bool OvrToolkitWrist { get; set; }
    /// <summary>Seconds between speed pop-ups while moving; 0 for none.</summary>
    public int OverlaySpeedSeconds { get; set; }
    public bool OverlayPeaks { get; set; } = true;
    public bool OverlayAnomalies { get; set; } = true;

    public List<string> Validate()
    {
        var errors = new List<string>();
        if (!IPAddress.TryParse(ReceiveAddress, out _)) errors.Add("The address is not a valid IP address.");
        if (ReceivePort is < 1 or > 65535) errors.Add("The port must be 1 to 65535.");
        if (!(DeltaWarnPercent > 0 && DeltaErrorPercent > DeltaWarnPercent))
            errors.Add("The warning threshold must be above 0 and below the error threshold.");
        if (!(TeleportThreshold > 0)) errors.Add("The teleport threshold must be above 0.");
        if (HistorySeconds is < 5 or > 300) errors.Add("History must be 5 to 300 seconds.");
        if (OverlaySpeedSeconds != 0 && OverlaySpeedSeconds is < 2 or > 600)
            errors.Add("Speed pop-ups must be 0 (off) or every 2 to 600 seconds.");
        if (!ShowKmh && !ShowMetresPerSecond && !ShowMph) errors.Add("Turn on at least one of km/h, m/s and mph.");
        return errors;
    }

    public DebuggerConfig Clone() => (DebuggerConfig)MemberwiseClone();
}
