using System;
using System.Globalization;
using LogViewer.Models;

namespace LogViewer.Services;

/// <summary>
/// Spalten der Tabelle als Schlüssel → Textwert eines Eintrags. Eine Stelle für Spaltenfilter und Kopieren (TSV).
/// Feste Spalten heißen wie ihre Überschrift, Zusatzspalten <c>prop:Name</c>.
/// </summary>
public static class LogColumns
{
    public const string PropertyPrefix = "prop:";
    public const string Time = "Zeit";
    public const string Level = "Level";
    public const string Message = "Nachricht";

    public static string ForProperty(string name) => PropertyPrefix + name;

    /// <summary>Überschrift für Anzeigen (Chips, Popup-Titel).</summary>
    public static string Label(string column) => column.StartsWith(PropertyPrefix, StringComparison.Ordinal) ? column[PropertyPrefix.Length..] : column;

    /// <summary>Textwert einer Spalte; null für unbekannte Spalten. Fehlende Werte sind "".</summary>
    public static Func<LogEntry, string>? Getter(string column) => column switch
    {
        Time => e => e.Timestamp == DateTime.MinValue ? "" : e.Timestamp.ToString("yyyy-MM-dd HH:mm:ss.fff", CultureInfo.InvariantCulture),
        "PC" => e => e.Machine,
        Level => e => e.Level.ToString(),
        "Thread" => e => e.Thread ?? "",
        "Quelle" => e => e.Source ?? "",
        "Logger" => e => e.Logger ?? "",
        "Datei" => e => e.File.Name,
        Message => e => e.Message,
        _ when column.StartsWith(PropertyPrefix, StringComparison.Ordinal) => PropertyGetter(column[PropertyPrefix.Length..]),
        _ => null,
    };

    private static Func<LogEntry, string> PropertyGetter(string name) => e => e[name] ?? "";

    /// <summary>Spalten, deren Werte sich als Liste zum Anhaken eignen (Zeit hat den Zeitfilter, Level die Pillen).</summary>
    public static bool SupportsValueList(string column) => column is not (Time or Level);
}
