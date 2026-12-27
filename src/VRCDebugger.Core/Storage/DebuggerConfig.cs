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
    /// <summary>Parameters left out of the list, see <see cref="Logic.NamePatterns"/>.</summary>
    public string HiddenParameters { get; set; } = "";

    public List<string> Validate()
    {
        var errors = new List<string>();
        if (!IPAddress.TryParse(ReceiveAddress, out _)) errors.Add("The address is not a valid IP address.");
        if (ReceivePort is < 1 or > 65535) errors.Add("The port must be 1 to 65535.");
        if (!(DeltaWarnPercent > 0 && DeltaErrorPercent > DeltaWarnPercent))
            errors.Add("The warning threshold must be above 0 and below the error threshold.");
        if (!(TeleportThreshold > 0)) errors.Add("The teleport threshold must be above 0.");
        if (HistorySeconds is < 5 or > 300) errors.Add("History must be 5 to 300 seconds.");
        return errors;
    }

    public DebuggerConfig Clone() => (DebuggerConfig)MemberwiseClone();
}
