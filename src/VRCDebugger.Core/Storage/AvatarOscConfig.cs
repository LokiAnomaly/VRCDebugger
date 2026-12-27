using System.Text.Json;

namespace VRCDebugger.Storage;

public sealed record DeclaredParameter(string Name, string Type, bool Writable);

/// <summary>
/// The per-avatar file VRChat writes to OSC\{userId}\Avatars\{avatarId}.json.
/// It holds the avatar's name and its parameters.
/// </summary>
public sealed record AvatarOscConfig(string Name, IReadOnlyList<DeclaredParameter> Parameters)
{
    public static string DefaultRoot => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "AppData", "LocalLow", "VRChat", "VRChat", "OSC");

    /// <summary>The newest readable file for this avatar, or null.</summary>
    public static AvatarOscConfig? Find(string root, string avatarId)
    {
        // The ID becomes part of a file name, so accept only the characters an ID can have.
        if (avatarId.Length == 0 || !avatarId.All(ch => char.IsAsciiLetterOrDigit(ch) || ch is '_' or '-')) return null;
        try
        {
            if (!Directory.Exists(root)) return null;
            var file = Directory.EnumerateDirectories(root)
                .Select(user => new FileInfo(Path.Combine(user, "Avatars", avatarId + ".json")))
                .Where(f => f.Exists)
                .MaxBy(f => f.LastWriteTimeUtc);
            return file is null ? null : Parse(File.ReadAllText(file.FullName));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException) { return null; }
    }

    private static AvatarOscConfig? Parse(string json)
    {
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;
        if (root.ValueKind != JsonValueKind.Object) return null;

        static string Text(JsonElement e, string key) =>
            e.ValueKind == JsonValueKind.Object && e.TryGetProperty(key, out var v) && v.ValueKind == JsonValueKind.String
                ? v.GetString()! : "";

        const string prefix = "/avatar/parameters/";
        var parameters = new List<DeclaredParameter>();
        if (root.TryGetProperty("parameters", out var list) && list.ValueKind == JsonValueKind.Array)
            foreach (var item in list.EnumerateArray())
            {
                if (item.ValueKind != JsonValueKind.Object) continue;
                var writable = item.TryGetProperty("input", out var input);
                if (!item.TryGetProperty("output", out var output)) output = input;
                var address = Text(output, "address");
                if (address.StartsWith(prefix, StringComparison.Ordinal))
                    parameters.Add(new(address[prefix.Length..], Text(output, "type"), writable));
            }
        return new(Text(root, "name"), parameters);
    }
}
