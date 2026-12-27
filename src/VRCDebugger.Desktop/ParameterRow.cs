using System.ComponentModel;
using VRCDebugger.Logic;

namespace VRCDebugger.Desktop;

/// <summary>A line of the parameter list. Only tells the list about values that really changed.</summary>
public sealed class ParameterRow(Parameter parameter) : INotifyPropertyChanged
{
    private string _value = parameter.Text;
    private string _type = parameter.Type;
    private int _changes = parameter.Changes;

    public Parameter Parameter => parameter;
    public string Name => parameter.Name;
    public string Kind => parameter.BuiltIn ? "VRChat" : "Avatar";
    public string Type => _type;
    public string Value => _value;
    public int Changes => _changes;
    public string Writable => parameter.Writable ? "yes" : "";

    public event PropertyChangedEventHandler? PropertyChanged;

    public void Update()
    {
        if (_changes == parameter.Changes) return;
        _changes = parameter.Changes;
        _value = parameter.Text;
        _type = parameter.Type;
        foreach (var name in new[] { nameof(Value), nameof(Changes), nameof(Type) })
            PropertyChanged?.Invoke(this, new(name));
    }
}
