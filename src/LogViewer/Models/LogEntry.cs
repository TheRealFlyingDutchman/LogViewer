using System;
using System.Text;

namespace LogViewer.Models;

/// <summary>Einheitlicher, typisierter Logeintrag – unabhängig vom Quellformat.</summary>
public sealed class LogEntry
{
    public static readonly string[] NoProperties = Array.Empty<string>();

    public required DateTime Timestamp { get; init; }
    public required LogLevel Level { get; init; }
    public string? Exception { get; set; }
    public string? Source { get; init; }
    public string? Thread { get; init; }
    public string? Logger { get; init; }
    /// <summary>Werte der Zusatzspalten; die Namen stehen einmalig in <see cref="LogFileInfo.PropertyNames"/>.</summary>
    public string[] PropertyValues { get; init; } = NoProperties;
    public required LogFileInfo File { get; init; }
    /// <summary>1-basierte Zeilennummer der ersten Zeile des Eintrags.</summary>
    public required int LineNumber { get; init; }

    // ── Rohtext ──
    // Gespeichert als UTF-8 (1 Byte pro Zeichen bei normalem Text) statt als .NET-String (2 Byte pro Zeichen).
    // Bei großen Logs ist der Rohtext der größte Posten im Speicher; als String wird er nur bei Bedarf erzeugt.
    private byte[] raw = Array.Empty<byte>();

    /// <summary>Originaltext inkl. Fortsetzungszeilen (bei jedem Zugriff aus UTF-8 erzeugt).</summary>
    public required string RawText
    {
        get => Encoding.UTF8.GetString(raw);
        init => raw = Encoding.UTF8.GetBytes(value);
    }

    /// <summary>Rohtext als UTF-8 – für Suche ohne String-Erzeugung.</summary>
    public ReadOnlySpan<byte> RawUtf8 => raw;

    /// <summary>Fortsetzungszeilen anhängen (Stacktrace, Live-Nachschub).</summary>
    public void AppendRaw(string text)
    {
        var extra = Encoding.UTF8.GetByteCount(text);
        var combined = new byte[raw.Length + extra];
        raw.CopyTo(combined, 0);
        Encoding.UTF8.GetBytes(text, combined.AsSpan(raw.Length));
        raw = combined;
    }

    // ── Nachricht ──
    private string? message;
    private int messageStart = -1;
    private int messageLength;

    /// <summary>
    /// Nachricht. Bei einzeiligen Einträgen nur ein Ausschnitt aus dem Rohtext (kein zweiter Speicher);
    /// sobald sie gesetzt wird (z. B. Folgezeilen angehängt), ein eigener Text.
    /// </summary>
    public string Message
    {
        get => message ?? (messageStart >= 0 ? Encoding.UTF8.GetString(raw, messageStart, messageLength) : "");
        set { message = value; messageStart = -1; }
    }

    /// <summary>Nachricht als Ausschnitt des Rohtexts, in UTF-8-Bytes (vom Parser).</summary>
    public void SetMessageRange(int byteStart, int byteLength)
    {
        message = null;
        messageStart = byteStart;
        messageLength = byteLength;
    }

    public string Machine => File.Machine;

    /// <summary>Erste Zeile der Nachricht (für die einzeilige Tabellenansicht).</summary>
    public string MessageLine
    {
        get
        {
            var text = Message;
            var newline = text.IndexOf('\n');
            return newline < 0 ? text : text[..newline].TrimEnd('\r') + " …";
        }
    }

    /// <summary>Zusatzspalte per Name – für Bindings wie <c>{Binding [Host]}</c>.</summary>
    public string? this[string name] => GetProperty(name);

    /// <summary>Wert einer Zusatzspalte oder null.</summary>
    public string? GetProperty(string name)
    {
        var names = File.PropertyNames;
        for (var i = 0; i < names.Count && i < PropertyValues.Length; i++)
            if (string.Equals(names[i], name, StringComparison.OrdinalIgnoreCase)) return PropertyValues[i];
        return null;
    }
}
