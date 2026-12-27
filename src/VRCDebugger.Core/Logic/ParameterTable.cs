using System.Globalization;
using VRCDebugger.Storage;

namespace VRCDebugger.Logic;

/// <summary>One received value. <paramref name="Text"/> is set only for values that are not numbers.</summary>
public readonly record struct ParameterSample(double Time, double Value, string? Text = null);

/// <summary>One avatar parameter, as far as OSC and VRChat's avatar file tell.</summary>
public sealed class Parameter
{
    /// <summary>How many values are kept per parameter.</summary>
    public const int MaxSamples = 30_000;

    private readonly Queue<ParameterSample> _history = new();

    public required string Name { get; init; }
    public IReadOnlyCollection<ParameterSample> History => _history;

    internal void Remember(double time, object value)
    {
        _history.Enqueue(value is float or int or bool
            ? new ParameterSample(time, Convert.ToDouble(value))
            : new ParameterSample(time, double.NaN, Convert.ToString(value, CultureInfo.InvariantCulture)));
        if (_history.Count > MaxSamples) _history.Dequeue();
    }
    public string Type { get; set; } = "";
    public object? Value { get; set; }
    public int Changes { get; set; }
    /// <summary>True if the avatar file says OSC programs can set it.</summary>
    public bool Writable { get; set; }
    public bool BuiltIn => ParameterTable.BuiltInNames.Contains(Name);

    public string Text => Value switch
    {
        null => "–",
        bool b => b ? "true" : "false",
        float f => f.ToString("0.####", CultureInfo.InvariantCulture),
        _ => Convert.ToString(Value, CultureInfo.InvariantCulture) ?? "",
    };
}

/// <summary>The parameters of the avatar in use.</summary>
public sealed class ParameterTable
{
    public const string Prefix = "/avatar/parameters/";

    /// <summary>Parameters VRChat provides for every avatar that declares them.</summary>
    public static readonly IReadOnlySet<string> BuiltInNames = new HashSet<string>
    {
        "IsLocal", "PreviewMode", "Viseme", "Voice", "GestureLeft", "GestureRight", "GestureLeftWeight",
        "GestureRightWeight", "AngularY", "VelocityX", "VelocityY", "VelocityZ", "VelocityMagnitude", "Upright",
        "Grounded", "Seated", "AFK", "TrackingType", "VRMode", "MuteSelf", "InStation", "Earmuffs",
        "IsOnFriendsList", "AvatarVersion", "IsAnimatorEnabled", "ScaleModified", "ScaleFactor",
        "ScaleFactorInverse", "EyeHeightAsMeters", "EyeHeightAsPercent",
    };

    private readonly Dictionary<string, Parameter> _parameters = new(StringComparer.Ordinal);

    public string? AvatarId { get; private set; }
    public string? AvatarName { get; private set; }
    public IReadOnlyCollection<Parameter> All => _parameters.Values;
    /// <summary>Goes up when parameters are added or removed (not when a value changes).</summary>
    public long ListVersion { get; private set; }

    public Parameter? Find(string name) => _parameters.GetValueOrDefault(name);

    public double? Number(string name) => Find(name)?.Value is float or int or bool ? Convert.ToDouble(Find(name)!.Value) : null;

    public void Set(string name, object value, double time = 0)
    {
        var p = Get(name);
        p.Value = value;
        p.Changes++;
        p.Remember(time, value);
        if (p.Type.Length == 0) p.Type = value switch { bool => "Bool", int => "Int", float => "Float", _ => "Text" };
    }

    private Parameter Get(string name)
    {
        if (_parameters.TryGetValue(name, out var p)) return p;
        ListVersion++;
        return _parameters[name] = new Parameter { Name = name };
    }

    /// <summary>A different avatar: forget the old one's parameters and list what its file declares.</summary>
    public void ChangeAvatar(string id, AvatarOscConfig? file)
    {
        Clear();
        AvatarId = id;
        AvatarName = file?.Name;
        foreach (var declared in file?.Parameters ?? [])
        {
            var p = Get(declared.Name);
            p.Type = declared.Type;
            p.Writable = declared.Writable;
        }
    }

    public void Clear()
    {
        _parameters.Clear();
        AvatarId = AvatarName = null;
        ListVersion++;
    }
}
