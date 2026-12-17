using System.IO;
using System.Text.RegularExpressions;

namespace LogViewer.Configuration;

/// <summary>Ermittelt den PC-Namen aus dem Dateinamen.</summary>
public static class MachineName
{
    /// <summary>Mit Muster: Gruppe „machine“. Ohne Muster (oder ohne Treffer): Teil vor dem ersten „_“, sonst Name ohne Endung.</summary>
    public static string FromFileName(string fileName, string? pattern)
    {
        if (!string.IsNullOrEmpty(pattern))
        {
            var match = Regex.Match(fileName, pattern, RegexOptions.IgnoreCase);
            if (match.Success && match.Groups["machine"] is { Success: true, Length: > 0 } group) return group.Value;
        }
        var name = Path.GetFileNameWithoutExtension(fileName);
        var underscore = name.IndexOf('_');
        return underscore > 0 ? name[..underscore] : name;
    }
}
