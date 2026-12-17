using System;
using System.Collections.Generic;

namespace LogViewer.Configuration;

/// <summary>Art der Logdatei. Jeder Typ hat genau einen Parser (siehe <c>LogParserFactory</c>).</summary>
public enum LogFormatType
{
    /// <summary>Eine Zeile pro Eintrag, Felder durch ein Trennzeichen getrennt.</summary>
    Delimited,
    /// <summary>Ein JSON-Objekt pro Zeile – vorgesehen, noch nicht implementiert.</summary>
    JsonLines,
}

/// <summary>Umgang mit Zeilen, die keinen gültigen Zeitstempel haben (z. B. Stacktraces).</summary>
public enum MultilineMode
{
    AppendToMessage,
    AppendToException,
    Ignore,
}

/// <summary>Wurzel der LogFormats.json.</summary>
public sealed class LogFormatsFile
{
    public List<LogFormatDefinition> Formats { get; set; } = new();
}

/// <summary>Ein Logformat, so wie es in der LogFormats.json steht (reines Datenobjekt).</summary>
public sealed class LogFormatDefinition
{
    /// <summary>Spaltennamen mit fester Bedeutung; alle anderen werden Zusatzspalten.</summary>
    public static readonly IReadOnlyList<string> KnownColumns = new[] { "Timestamp", "Level", "Message", "Source", "Thread", "Logger", "Exception" };
    /// <summary>Platzhalter für eine Spalte, die übersprungen wird.</summary>
    public const string IgnoredColumn = "_";

    public string Name { get; set; } = "";
    public LogFormatType Type { get; set; } = LogFormatType.Delimited;
    /// <summary>Dateinamensmuster (* und ?), ohne Groß-/Kleinschreibung.</summary>
    public List<string> FilePatterns { get; set; } = new();
    public string Encoding { get; set; } = "utf-8";
    public string Delimiter { get; set; } = "|";
    /// <summary>Spaltenreihenfolge in der Zeile. Die letzte Spalte erhält den Rest der Zeile.</summary>
    public List<string> Columns { get; set; } = new();
    public string TimestampFormat { get; set; } = "";
    /// <summary>Rohwert in der Datei → Name eines <see cref="Models.LogLevel"/>. Ergänzt die eingebauten Zuordnungen.</summary>
    public Dictionary<string, string> Levels { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    public MultilineMode Multiline { get; set; } = MultilineMode.AppendToMessage;
    /// <summary>Optionaler Regex mit Gruppe <c>machine</c>, angewendet auf den Dateinamen.</summary>
    public string? MachinePattern { get; set; }

    /// <summary>Zusatzspalten (alles außer den bekannten Namen und „_“) in Dateireihenfolge.</summary>
    public List<string> GetPropertyColumns()
    {
        var result = new List<string>();
        foreach (var column in Columns)
            if (column != IgnoredColumn && !IsKnownColumn(column)) result.Add(column);
        return result;
    }

    public static bool IsKnownColumn(string column)
    {
        foreach (var known in KnownColumns)
            if (string.Equals(known, column, StringComparison.OrdinalIgnoreCase)) return true;
        return false;
    }
}
