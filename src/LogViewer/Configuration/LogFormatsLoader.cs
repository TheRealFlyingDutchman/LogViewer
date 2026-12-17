using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Enumeration;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace LogViewer.Configuration;

/// <summary>Ergebnis des Ladens: entweder gültige Formate oder eine Liste von Fehlern (dann keine Formate).</summary>
public sealed class LogFormatsLoadResult
{
    public LogFormatsLoadResult(string? source, IReadOnlyList<LogFormatDefinition> formats, IReadOnlyList<string> errors)
    {
        Source = source;
        Formats = formats;
        Errors = errors;
    }

    /// <summary>Pfad der geladenen Datei; null, wenn keine gefunden wurde.</summary>
    public string? Source { get; }
    public IReadOnlyList<LogFormatDefinition> Formats { get; }
    public IReadOnlyList<string> Errors { get; }
    public bool IsValid => Errors.Count == 0;

    /// <summary>Erstes Format (in Dateireihenfolge), dessen Muster auf den Dateinamen passt.</summary>
    public LogFormatDefinition? FindFormat(string fileName)
    {
        foreach (var format in Formats)
            foreach (var pattern in format.FilePatterns)
                if (FileSystemName.MatchesSimpleExpression(pattern, fileName, ignoreCase: true)) return format;
        return null;
    }
}

/// <summary>Liest und validiert die LogFormats.json.</summary>
public static class LogFormatsLoader
{
    public const string FileName = "LogFormats.json";

    private static readonly HashSet<string> RootFields = new(StringComparer.OrdinalIgnoreCase) { "formats" };
    private static readonly HashSet<string> FormatFields = new(StringComparer.OrdinalIgnoreCase)
        { "name", "type", "filePatterns", "encoding", "delimiter", "columns", "timestampFormat", "levels", "multiline", "machinePattern" };

    private static readonly JsonSerializerOptions Options = new()
    {
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
        Converters = { new JsonStringEnumConverter(allowIntegerValues: false) },
    };

    /// <summary>LogFormats.json im Log-Ordner, sonst die mitgelieferte neben der EXE, sonst null.</summary>
    public static string? FindConfig(string logFolder)
    {
        var local = Path.Combine(logFolder, FileName);
        if (File.Exists(local)) return local;
        var shipped = Path.Combine(AppContext.BaseDirectory, FileName);
        return File.Exists(shipped) ? shipped : null;
    }

    public static LogFormatsLoadResult LoadForFolder(string logFolder)
    {
        var path = FindConfig(logFolder);
        return path == null
            ? Failed(null, $"Keine {FileName} gefunden – weder in \"{logFolder}\" noch neben dem Programm.")
            : Load(path);
    }

    public static LogFormatsLoadResult Load(string path)
    {
        string json;
        try { json = File.ReadAllText(path); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return Failed(path, $"Datei kann nicht gelesen werden: {ex.Message}"); }
        return Parse(json, path);
    }

    /// <summary>Parst den JSON-Text. <paramref name="source"/> erscheint nur in der Ergebnisangabe.</summary>
    public static LogFormatsLoadResult Parse(string json, string? source)
    {
        var errors = new List<string>();
        LogFormatsFile? file;
        try
        {
            using var document = JsonDocument.Parse(json, new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true });
            CheckUnknownFields(document.RootElement, errors);
            if (errors.Count > 0) return new(source, Array.Empty<LogFormatDefinition>(), errors);
            file = document.RootElement.Deserialize<LogFormatsFile>(Options);
        }
        catch (JsonException ex)
        {
            return Failed(source, Describe(ex));
        }

        if (file == null) return Failed(source, "Die Datei ist leer.");
        foreach (var format in file.Formats ?? new())
            if (format != null) Normalize(format);
        errors.AddRange(LogFormatValidator.Validate(file));
        return errors.Count == 0 ? new(source, file.Formats!, errors) : new(source, Array.Empty<LogFormatDefinition>(), errors);
    }

    private static void Normalize(LogFormatDefinition format)
    {
        // null aus dem JSON ("levels": null) auf Defaults setzen, Level-Schlüssel ohne Groß-/Kleinschreibung
        format.FilePatterns ??= new();
        format.Columns ??= new();
        format.Encoding ??= "utf-8";
        format.Delimiter ??= "";
        format.TimestampFormat ??= "";
        format.Levels = new Dictionary<string, string>(format.Levels ?? new(), StringComparer.OrdinalIgnoreCase);
    }

    private static void CheckUnknownFields(JsonElement root, List<string> errors)
    {
        if (root.ValueKind != JsonValueKind.Object) { errors.Add("Die Datei muss ein JSON-Objekt { \"formats\": [ ... ] } enthalten."); return; }
        foreach (var property in root.EnumerateObject())
            if (!RootFields.Contains(property.Name)) errors.Add($"Unbekanntes Feld \"{property.Name}\" auf oberster Ebene. Erlaubt: \"formats\".");

        if (!root.TryGetProperty("formats", out var formats)) { errors.Add("Feld \"formats\" fehlt."); return; }
        if (formats.ValueKind != JsonValueKind.Array) { errors.Add("\"formats\" muss eine Liste [ ... ] sein."); return; }
        var index = 0;
        foreach (var format in formats.EnumerateArray())
        {
            index++;
            if (format.ValueKind != JsonValueKind.Object) continue;
            var name = format.TryGetProperty("name", out var n) && n.ValueKind == JsonValueKind.String ? $"\"{n.GetString()}\" " : "";
            foreach (var property in format.EnumerateObject())
                if (!FormatFields.Contains(property.Name))
                    errors.Add($"Format {name}(Nr. {index}): Unbekanntes Feld \"{property.Name}\" – Tippfehler? Erlaubt: {string.Join(", ", FormatFields)}.");
        }
    }

    private static string Describe(JsonException ex)
    {
        // Syntaxfehler haben Zeile/Spalte, Typfehler (z. B. falscher Enum-Wert) haben einen Pfad.
        var position = ex.LineNumber is { } line ? $"Zeile {line + 1}, Spalte {(ex.BytePositionInLine ?? 0) + 1}: " : "";
        var path = string.IsNullOrEmpty(ex.Path) || ex.Path == "$" ? null : ex.Path;
        if (path != null)
        {
            var field = path[(path.LastIndexOf('.') + 1)..];
            var allowed = field.ToLowerInvariant() switch
            {
                "type" => " Erlaubt: " + string.Join(", ", Enum.GetNames<LogFormatType>()) + ".",
                "multiline" => " Erlaubt: " + string.Join(", ", Enum.GetNames<MultilineMode>()) + ".",
                _ => "",
            };
            return $"{position}Wert bei {Readable(path)} hat den falschen Typ oder ist ungültig.{allowed}";
        }
        var detail = ex.Message;
        var cut = detail.IndexOf(" Path:", StringComparison.Ordinal);
        if (cut > 0) detail = detail[..cut];
        return $"{position}Ungültiges JSON – {detail}";
    }

    /// <summary>"$.formats[0].type" → "formats[1].type" (1-basiert, wie in den übrigen Meldungen).</summary>
    private static string Readable(string path) =>
        Regex.Replace(path.TrimStart('$', '.'), @"\[(\d+)\]", m => $"[Nr. {int.Parse(m.Groups[1].Value) + 1}]");

    private static LogFormatsLoadResult Failed(string? source, string error) =>
        new(source, Array.Empty<LogFormatDefinition>(), new[] { error });
}
