using System;
using System.Text;

namespace LogViewer.Services;

/// <summary>
/// „Enthält“-Suche ohne Groß-/Kleinschreibung direkt in UTF-8-Bytes – ohne für jeden Eintrag einen String zu erzeugen.
/// Für ASCII-Suchbegriffe (der Normalfall) reine Byte-Suche; mit Umlauten wird der Text dekodiert.
/// </summary>
public sealed class Utf8TextMatcher
{
    private readonly string text;
    private readonly byte[] lower;
    private readonly byte first;
    private readonly byte firstUpper;
    private readonly bool ascii;

    public Utf8TextMatcher(string text)
    {
        this.text = text;
        ascii = Ascii.IsValid(text);
        lower = ascii ? Encoding.ASCII.GetBytes(text.ToLowerInvariant()) : Array.Empty<byte>();
        if (lower.Length > 0)
        {
            first = lower[0];
            firstUpper = (byte)char.ToUpperInvariant((char)first);
        }
    }

    public bool IsMatch(ReadOnlySpan<byte> utf8)
    {
        if (!ascii) return Encoding.UTF8.GetString(utf8).Contains(text, StringComparison.OrdinalIgnoreCase);
        if (lower.Length == 0) return true;
        var offset = 0;
        while (offset <= utf8.Length - lower.Length)
        {
            var index = utf8[offset..].IndexOfAny(first, firstUpper);
            if (index < 0) return false;
            offset += index;
            if (offset > utf8.Length - lower.Length) return false;
            if (Ascii.EqualsIgnoreCase(utf8.Slice(offset, lower.Length), lower)) return true;
            offset++;
        }
        return false;
    }
}
