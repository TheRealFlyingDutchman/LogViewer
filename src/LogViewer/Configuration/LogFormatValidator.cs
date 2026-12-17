using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using LogViewer.Models;

namespace LogViewer.Configuration;

/// <summary>Prüft eine geladene LogFormats.json und sammelt alle Fehler als verständliche Meldungen.</summary>
public static class LogFormatValidator
{
    private static readonly string AllowedLevels = string.Join(", ", Enum.GetNames<LogLevel>());

    public static List<string> Validate(LogFormatsFile file)
    {
        var errors = new List<string>();
        if (file.Formats == null || file.Formats.Count == 0)
        {
            errors.Add("\"formats\" ist leer – es muss mindestens ein Format definiert sein.");
            return errors;
        }

        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        for (var i = 0; i < file.Formats.Count; i++)
        {
            var format = file.Formats[i];
            if (format == null) { errors.Add($"Format Nr. {i + 1}: Eintrag ist leer (null)."); continue; }
            var label = string.IsNullOrWhiteSpace(format.Name) ? $"Format Nr. {i + 1}" : $"Format \"{format.Name}\" (Nr. {i + 1})";
            void Error(string text) => errors.Add($"{label}: {text}");

            if (string.IsNullOrWhiteSpace(format.Name)) Error("\"name\" fehlt.");
            else if (!names.Add(format.Name)) Error($"Der Name \"{format.Name}\" ist schon vergeben – Namen müssen eindeutig sein.");

            if (format.Type == LogFormatType.JsonLines) Error("Typ \"JsonLines\" wird noch nicht unterstützt. Erlaubt ist derzeit nur \"Delimited\".");

            ValidatePatterns(format.FilePatterns, Error);
            if (!Encodings.TryGet(format.Encoding, out _)) Error($"Encoding \"{format.Encoding}\" ist unbekannt (z. B. \"utf-8\", \"windows-1252\").");
            if (string.IsNullOrEmpty(format.Delimiter)) Error("\"delimiter\" darf nicht leer sein.");
            else if (format.Delimiter.Contains('\n') || format.Delimiter.Contains('\r')) Error("\"delimiter\" darf keinen Zeilenumbruch enthalten.");
            ValidateColumns(format.Columns, Error);
            ValidateTimestampFormat(format.TimestampFormat, Error);
            ValidateLevels(format.Levels, Error);
            ValidateMachinePattern(format.MachinePattern, Error);
        }
        return errors;
    }

    private static void ValidatePatterns(List<string>? patterns, Action<string> error)
    {
        if (patterns == null || patterns.Count == 0) { error("\"filePatterns\" ist leer – mindestens ein Muster wie \"*.log\" angeben."); return; }
        if (patterns.Any(string.IsNullOrWhiteSpace)) error("\"filePatterns\" enthält ein leeres Muster.");
        if (patterns.Any(p => p != null && (p.Contains('/') || p.Contains('\\')))) error("\"filePatterns\" gilt nur für Dateinamen und darf keinen Pfad enthalten.");
    }

    private static void ValidateColumns(List<string>? columns, Action<string> error)
    {
        if (columns == null || columns.Count == 0) { error("\"columns\" ist leer."); return; }
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var column in columns)
        {
            if (string.IsNullOrWhiteSpace(column)) { error("\"columns\" enthält einen leeren Spaltennamen (zum Überspringen \"_\" verwenden)."); continue; }
            if (column == LogFormatDefinition.IgnoredColumn) continue;
            if (!seen.Add(column)) error($"Spalte \"{column}\" kommt doppelt vor.");
        }
        foreach (var required in new[] { "Timestamp", "Message" })
            if (!seen.Contains(required)) error($"\"columns\" muss \"{required}\" enthalten.");
    }

    private static void ValidateTimestampFormat(string? format, Action<string> error)
    {
        if (string.IsNullOrWhiteSpace(format)) { error("\"timestampFormat\" fehlt (z. B. \"yyyy-MM-dd HH:mm:ss.fff\")."); return; }
        var sample = new DateTime(2026, 12, 17, 13, 45, 30, 123);
        try
        {
            var text = sample.ToString(format, CultureInfo.InvariantCulture);
            if (!DateTime.TryParseExact(text, format, CultureInfo.InvariantCulture, DateTimeStyles.None, out _))
                error($"\"timestampFormat\" \"{format}\" ist nicht eindeutig lesbar (Test: \"{text}\" lässt sich nicht zurücklesen).");
        }
        catch (FormatException)
        {
            error($"\"timestampFormat\" \"{format}\" ist kein gültiges Datumsformat.");
        }
    }

    private static void ValidateLevels(Dictionary<string, string>? levels, Action<string> error)
    {
        if (levels == null) return;
        foreach (var (raw, level) in levels)
        {
            if (string.IsNullOrWhiteSpace(raw)) error("\"levels\" enthält einen leeren Rohwert.");
            if (!Enum.TryParse<LogLevel>(level, ignoreCase: true, out _) || int.TryParse(level, out _))
                error($"Level-Zuordnung \"{raw}\" → \"{level}\" ist ungültig. Erlaubt: {AllowedLevels}.");
        }
    }

    private static void ValidateMachinePattern(string? pattern, Action<string> error)
    {
        if (pattern == null) return;
        try
        {
            var regex = new Regex(pattern);
            if (!regex.GetGroupNames().Contains("machine")) error($"\"machinePattern\" braucht eine Gruppe (?<machine>...), z. B. \"^(?<machine>[^_]+)_\".");
        }
        catch (ArgumentException ex)
        {
            error($"\"machinePattern\" ist kein gültiger regulärer Ausdruck: {ex.Message}");
        }
    }
}
