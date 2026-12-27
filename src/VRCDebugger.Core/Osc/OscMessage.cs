namespace VRCDebugger.Osc;

/// <summary>A single OSC message: an address plus typed arguments (int, float, string, bool).</summary>
public sealed record OscMessage(string Address, IReadOnlyList<object> Arguments)
{
    public static OscMessage Create(string address, params object[] args) => new(address, args);
}
