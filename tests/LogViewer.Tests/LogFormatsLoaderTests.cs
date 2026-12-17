using LogViewer.Configuration;

namespace LogViewer.Tests;

public class LogFormatsLoaderTests
{
    private const string Valid = """
        {
          // Kommentare und nachgestellte Kommas sind erlaubt
          "formats": [
            {
              "name": "App",
              "type": "Delimited",
              "filePatterns": [ "*_app_*.log" ],
              "columns": [ "Timestamp", "Level", "Thread", "Source", "Message" ],
              "timestampFormat": "yyyy-MM-dd HH:mm:ss.fff",
              "levels": { "X": "Error" },
              "multiline": "AppendToException",
            },
            {
              "name": "Fallback",
              "filePatterns": [ "*.log", "*.txt" ],
              "encoding": "windows-1252",
              "columns": [ "Timestamp", "Level", "Message" ],
              "timestampFormat": "dd.MM.yyyy HH:mm:ss"
            }
          ]
        }
        """;

    [Fact]
    public void Valid_config_loads_with_defaults()
    {
        var result = LogFormatsLoader.Parse(Valid, "test");

        Assert.True(result.IsValid, string.Join("\n", result.Errors));
        Assert.Equal(2, result.Formats.Count);
        var fallback = result.Formats[1];
        Assert.Equal(LogFormatType.Delimited, fallback.Type);
        Assert.Equal("|", fallback.Delimiter);
        Assert.Equal(MultilineMode.AppendToMessage, fallback.Multiline);
        Assert.Equal(MultilineMode.AppendToException, result.Formats[0].Multiline);
        Assert.True(result.Formats[0].Levels.ContainsKey("x"));
    }

    [Theory]
    [InlineData("PC1_app_2026.log", "App")]
    [InlineData("PC1_APP_2026.LOG", "App")]
    [InlineData("PC1_service.log", "Fallback")]
    [InlineData("notes.txt", "Fallback")]
    [InlineData("data.csv", null)]
    public void FindFormat_first_matching_pattern_wins(string fileName, string? expected)
    {
        var result = LogFormatsLoader.Parse(Valid, "test");
        Assert.Equal(expected, result.FindFormat(fileName)?.Name);
    }

    [Fact]
    public void Syntax_error_reports_line_and_column()
    {
        var result = LogFormatsLoader.Parse("{\n  \"formats\": [\n    { \"name\": \"A\" \"type\": \"Delimited\" }\n  ]\n}", "test");

        var error = Assert.Single(result.Errors);
        Assert.StartsWith("Zeile 3, Spalte", error);
        Assert.Contains("Ungültiges JSON", error);
        Assert.Empty(result.Formats);
    }

    [Fact]
    public void Invalid_enum_value_lists_allowed_values()
    {
        var json = Valid.Replace("\"type\": \"Delimited\"", "\"type\": \"Csv\"");
        var error = Assert.Single(LogFormatsLoader.Parse(json, "test").Errors);
        Assert.Contains("formats[Nr. 1].type", error);
        Assert.Contains("Delimited, JsonLines", error);
    }

    [Fact]
    public void Unknown_field_is_reported_as_typo()
    {
        var json = Valid.Replace("\"columns\": [ \"Timestamp\", \"Level\", \"Message\" ]", "\"colums\": [ \"Timestamp\", \"Level\", \"Message\" ]");
        var errors = LogFormatsLoader.Parse(json, "test").Errors;
        Assert.Contains(errors, e => e.Contains("\"Fallback\"") && e.Contains("Unbekanntes Feld \"colums\""));
    }

    [Fact]
    public void All_validation_errors_are_collected()
    {
        const string json = """
            {
              "formats": [
                {
                  "name": "A",
                  "type": "JsonLines",
                  "filePatterns": [],
                  "encoding": "utf8x",
                  "delimiter": "",
                  "columns": [ "Level", "Level", "Message" ],
                  "timestampFormat": "",
                  "levels": { "FTL": "Fatale" },
                  "machinePattern": "^([^_]+)_"
                },
                { "name": "a", "filePatterns": [ "*.log" ], "columns": [ "Timestamp", "Message" ], "timestampFormat": "HH:mm" }
              ]
            }
            """;

        var errors = LogFormatsLoader.Parse(json, "test").Errors;

        string[] expected =
        [
            "Format \"A\" (Nr. 1): Typ \"JsonLines\" wird noch nicht unterstützt",
            "Format \"A\" (Nr. 1): \"filePatterns\" ist leer",
            "Format \"A\" (Nr. 1): Encoding \"utf8x\" ist unbekannt",
            "Format \"A\" (Nr. 1): \"delimiter\" darf nicht leer sein",
            "Format \"A\" (Nr. 1): Spalte \"Level\" kommt doppelt vor",
            "Format \"A\" (Nr. 1): \"columns\" muss \"Timestamp\" enthalten",
            "Format \"A\" (Nr. 1): \"timestampFormat\" fehlt",
            "Format \"A\" (Nr. 1): Level-Zuordnung \"FTL\" → \"Fatale\" ist ungültig",
            "Format \"A\" (Nr. 1): \"machinePattern\" braucht eine Gruppe",
            "Format \"a\" (Nr. 2): Der Name \"a\" ist schon vergeben",
        ];
        foreach (var start in expected) Assert.Contains(errors, e => e.StartsWith(start, StringComparison.Ordinal));
        Assert.Equal(expected.Length, errors.Count);
    }

    [Fact]
    public void Empty_formats_is_an_error()
    {
        Assert.Contains("\"formats\" ist leer", Assert.Single(LogFormatsLoader.Parse("{ \"formats\": [] }", "test").Errors));
        Assert.Contains("\"formats\" fehlt", Assert.Single(LogFormatsLoader.Parse("{ }", "test").Errors));
    }

    [Fact]
    public void Shipped_default_config_is_valid()
    {
        var path = Path.Combine(AppContext.BaseDirectory, LogFormatsLoader.FileName);
        var result = LogFormatsLoader.Load(path);
        Assert.True(result.IsValid, string.Join("\n", result.Errors));
    }

    [Theory]
    [InlineData("PC-HALLE1_app_2026-12-17.log", null, "PC-HALLE1")]
    [InlineData("server.log", null, "server")]
    [InlineData("log-2026-BUERO3.txt", "-(?<machine>[A-Z0-9]+)\\.txt$", "BUERO3")]
    [InlineData("PC7_x.log", "nomatch(?<machine>.+)", "PC7")]
    public void Machine_from_file_name(string fileName, string? pattern, string expected) =>
        Assert.Equal(expected, MachineName.FromFileName(fileName, pattern));
}
