using System.IO.Enumeration;

namespace VRCDebugger.Logic;

/// <summary>
/// Names to leave out, such as <c>VF_*; *Tracking*</c>. Patterns are separated by commas or semicolons;
/// <c>*</c> stands for any text and <c>?</c> for one character. Capitals do not matter.
/// </summary>
public sealed class NamePatterns(string? text)
{
    private static readonly char[] Separators = [';', ',', '\n', '\r'];
    private readonly string[] _patterns = (text ?? "").Split(Separators,
        StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

    public bool Matches(string name) =>
        _patterns.Any(p => FileSystemName.MatchesSimpleExpression(p, name, ignoreCase: true));

    /// <summary>The list with one more exact name in it.</summary>
    public static string Add(string? text, string name)
    {
        // A separator inside a name would split it, so match that character with a wildcard instead.
        foreach (var separator in Separators) name = name.Replace(separator, '?');
        var list = (text ?? "").Trim().TrimEnd(';', ',').Trim();
        return list.Length == 0 ? name : list + "; " + name;
    }
}
