using System.Text.Json;

namespace VRCDebugger.Storage;

/// <summary>Loads/saves a snake_case JSON file. Saves are atomic (temp file + replace) so a crash can't corrupt counters.</summary>
public sealed class JsonFileStore<T> where T : class, new()
{
    private static readonly JsonSerializerOptions Options = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
        WriteIndented = true,
    };

    private readonly string _path;
    public JsonFileStore(string path) => _path = path;

    public T Load()
    {
        if (!File.Exists(_path)) return new T();
        using var stream = File.OpenRead(_path);
        return JsonSerializer.Deserialize<T>(stream, Options) ?? new T();
    }

    public void Save(T value)
    {
        var tmp = _path + ".tmp";
        File.WriteAllText(tmp, JsonSerializer.Serialize(value, Options));
        File.Move(tmp, _path, overwrite: true);
    }
}
