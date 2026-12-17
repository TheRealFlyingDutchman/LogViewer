using System.Text;
using LogViewer.Configuration;
using LogViewer.Models;
using LogViewer.Parsing;
using LogViewer.Services;

namespace LogViewer.Tests;

public class CompactRawTextTests
{
    private static readonly LogFileInfo File = new("x", "PC1_app.log", "PC1", 0, DateTime.Now, "Test", []);

    private static LogFormatDefinition Format() => new()
    {
        Name = "Test", FilePatterns = ["*.log"], Columns = ["Timestamp", "Level", "Source", "Message"],
        TimestampFormat = "yyyy-MM-dd HH:mm:ss", Multiline = MultilineMode.AppendToMessage,
    };

    [Fact]
    public void Message_slice_is_correct_with_umlauts_before_it()
    {
        var entry = Assert.Single(LogParserFactory.Create(Format()).Parse(new StringReader("2026-12-17 10:00:00|INF|Größenprüfung|Gewicht außerhalb Toleranz ✓"), File));
        Assert.Equal("Größenprüfung", entry.Source);
        Assert.Equal("Gewicht außerhalb Toleranz ✓", entry.Message);
        Assert.Equal("2026-12-17 10:00:00|INF|Größenprüfung|Gewicht außerhalb Toleranz ✓", entry.RawText);
    }

    [Fact]
    public void Raw_text_is_stored_as_utf8_and_appendable()
    {
        var entry = new LogEntry { Timestamp = DateTime.Now, Level = LogLevel.Information, File = File, LineNumber = 1, RawText = "abc|Größe" };
        Assert.Equal(Encoding.UTF8.GetByteCount("abc|Größe"), entry.RawUtf8.Length);
        entry.AppendRaw("\n  at Foo()");
        Assert.Equal("abc|Größe\n  at Foo()", entry.RawText);
    }

    [Theory]
    [InlineData("Request GET /api/orders/12345", "ORDERS/123", true)]
    [InlineData("Request GET /api/orders/12345", "orders/9", false)]
    [InlineData("Gewicht außerhalb Toleranz", "AUSSERHALB", false)]
    [InlineData("Gewicht außerhalb Toleranz", "AUßERHALB", true)]
    [InlineData("Gewicht außerhalb Toleranz", "toleranz", true)]
    [InlineData("kurz", "viel zu lang", false)]
    [InlineData("aaab", "aab", true)]
    [InlineData("x", "", true)]
    public void Utf8_matcher_is_case_insensitive(string text, string needle, bool expected) =>
        Assert.Equal(expected, new Utf8TextMatcher(needle).IsMatch(Encoding.UTF8.GetBytes(text)));
}
