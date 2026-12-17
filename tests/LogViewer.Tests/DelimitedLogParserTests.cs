using System.Text;
using LogViewer.Configuration;
using LogViewer.Models;
using LogViewer.Parsing;

namespace LogViewer.Tests;

public class DelimitedLogParserTests
{
    private static readonly LogFileInfo File = new("C:\\logs\\PC1_app.log", "PC1_app.log", "PC1", 0, DateTime.Now, "Test", ["Host"]);

    private static LogFormatDefinition Format(MultilineMode multiline = MultilineMode.AppendToException, params string[] columns) => new()
    {
        Name = "Test",
        FilePatterns = ["*.log"],
        Columns = columns.Length > 0 ? [.. columns] : ["Timestamp", "Level", "Thread", "Source", "Message"],
        TimestampFormat = "yyyy-MM-dd HH:mm:ss.fff",
        Multiline = multiline,
        Levels = new(StringComparer.OrdinalIgnoreCase) { ["Achtung"] = "Warning" },
    };

    private static List<LogEntry> Parse(LogFormatDefinition format, string text) =>
        LogParserFactory.Create(format).Parse(new StringReader(text), File).ToList();

    [Fact]
    public void Columns_are_mapped_in_configured_order()
    {
        var entry = Assert.Single(Parse(Format(), "2026-12-17 12:01:02.123|INF| 12 |Api|Request gestartet"));

        Assert.Equal(new DateTime(2026, 12, 17, 12, 1, 2, 123), entry.Timestamp);
        Assert.Equal(LogLevel.Information, entry.Level);
        Assert.Equal("12", entry.Thread);
        Assert.Equal("Api", entry.Source);
        Assert.Equal("Request gestartet", entry.Message);
        Assert.Equal(1, entry.LineNumber);
        Assert.Equal("PC1", entry.Machine);
    }

    [Fact]
    public void Last_column_keeps_delimiters()
    {
        var entry = Assert.Single(Parse(Format(), "2026-12-17 12:01:02.123|INF|1|Api|a|b|c"));
        Assert.Equal("a|b|c", entry.Message);
    }

    [Fact]
    public void Extra_columns_become_properties_and_ignored_columns_are_skipped()
    {
        var format = Format(MultilineMode.AppendToMessage, "Timestamp", "_", "Host", "Level", "Message");
        var entry = Assert.Single(Parse(format, "2026-12-17 12:01:02.123|egal|srv01|ERR|kaputt"));

        Assert.Equal(["srv01"], entry.PropertyValues);
        Assert.Equal("srv01", entry.GetProperty("host"));
        Assert.Equal(LogLevel.Error, entry.Level);
        Assert.Equal("kaputt", entry.Message);
    }

    [Theory]
    [InlineData("INF", LogLevel.Information)]
    [InlineData("warning", LogLevel.Warning)]
    [InlineData("FATAL", LogLevel.Critical)]
    [InlineData("vrb", LogLevel.Trace)]
    [InlineData("achtung", LogLevel.Warning)]
    [InlineData("???", LogLevel.Unknown)]
    public void Level_mapping_uses_defaults_and_config(string raw, LogLevel expected)
    {
        var entry = Assert.Single(Parse(Format(), $"2026-12-17 12:01:02.123|{raw}|1|Api|x"));
        Assert.Equal(expected, entry.Level);
    }

    private const string WithStackTrace = """
        2026-12-17 12:01:02.123|ERR|1|Api|Fehler beim Speichern
        System.InvalidOperationException: kaputt
           at Foo.Bar()

        2026-12-17 12:01:03.000|INF|1|Api|weiter
        """;

    [Fact]
    public void Multiline_append_to_exception()
    {
        var entries = Parse(Format(MultilineMode.AppendToException), WithStackTrace);

        Assert.Equal(2, entries.Count);
        Assert.Equal("Fehler beim Speichern", entries[0].Message);
        Assert.Equal("System.InvalidOperationException: kaputt\n   at Foo.Bar()", entries[0].Exception);
        Assert.Contains("at Foo.Bar()", entries[0].RawText);
        Assert.Equal(5, entries[1].LineNumber);
        Assert.Null(entries[1].Exception);
    }

    [Fact]
    public void Multiline_append_to_message()
    {
        var entries = Parse(Format(MultilineMode.AppendToMessage), WithStackTrace);
        Assert.Equal("Fehler beim Speichern\nSystem.InvalidOperationException: kaputt\n   at Foo.Bar()", entries[0].Message);
        Assert.Null(entries[0].Exception);
    }

    [Fact]
    public void Multiline_ignore()
    {
        var entries = Parse(Format(MultilineMode.Ignore), WithStackTrace);
        Assert.Equal(2, entries.Count);
        Assert.Equal("Fehler beim Speichern", entries[0].Message);
        Assert.Null(entries[0].Exception);
    }

    [Fact]
    public void Text_before_first_entry_is_kept()
    {
        var entries = Parse(Format(), "Logfile gestartet\n2026-12-17 12:01:02.123|INF|1|Api|x");
        Assert.Equal(2, entries.Count);
        Assert.Equal("Logfile gestartet", entries[0].Message);
        Assert.Equal(LogLevel.Unknown, entries[0].Level);
    }

    [Fact]
    public void Short_line_with_timestamp_fills_missing_columns_with_empty_values()
    {
        var entry = Assert.Single(Parse(Format(), "2026-12-17 12:01:02.123|WRN"));
        Assert.Equal(LogLevel.Warning, entry.Level);
        Assert.Equal("", entry.Message);
        Assert.Equal("", entry.Source);
    }

    [Fact]
    public void Multi_character_delimiter()
    {
        var format = Format();
        format.Delimiter = " | ";
        var entry = Assert.Single(Parse(format, "2026-12-17 12:01:02.123 | DBG | 3 | Db | Abfrage | 12 ms"));
        Assert.Equal(LogLevel.Debug, entry.Level);
        Assert.Equal("Abfrage | 12 ms", entry.Message);
    }

    [Fact]
    public void Windows_1252_umlauts_are_decoded()
    {
        var bytes = Encodings.Get("windows-1252").GetBytes("2026-12-17 12:01:02.123|INF|1|Lager|Größe geändert");
        using var reader = new StreamReader(new MemoryStream(bytes), Encodings.Get("windows-1252"));
        var entry = Assert.Single(LogParserFactory.Create(Format()).Parse(reader, File));
        Assert.Equal("Größe geändert", entry.Message);
    }

    [Fact]
    public void Line_numbers_continue_from_offset()
    {
        var entry = Assert.Single(LogParserFactory.Create(Format()).Parse(new StringReader("2026-12-17 12:01:02.123|INF|1|Api|x"), File, firstLineNumber: 42));
        Assert.Equal(42, entry.LineNumber);
    }

    [Fact]
    public void JsonLines_is_not_supported_yet()
    {
        var format = Format();
        format.Type = LogFormatType.JsonLines;
        Assert.Throws<NotSupportedException>(() => LogParserFactory.Create(format));
    }
}
