using LogViewer.Models;
using LogViewer.Services;
using LogViewer.ViewModels;

namespace LogViewer.Tests;

public class ColumnFilterTests
{
    private static readonly LogFileInfo Pc1 = new("a", "PC1_app.log", "PC1", 0, DateTime.Now, "App", ["Station"]);
    private static readonly LogFileInfo Pc2 = new("b", "PC2_app.log", "PC2", 0, DateTime.Now, "App", ["Station"]);

    private static LogEntry Entry(LogFileInfo file, string source, string station, string message = "x", LogLevel level = LogLevel.Information) => new()
    {
        Timestamp = new DateTime(2026, 12, 17, 10, 0, 0), Level = level, Message = message, Source = source,
        PropertyValues = [station], File = file, LineNumber = 1, RawText = message,
    };

    private static readonly List<LogEntry> Entries =
    [
        Entry(Pc1, "Api", "Station 1"),
        Entry(Pc1, "Db", "Station 2"),
        Entry(Pc2, "Api", ""),
        Entry(Pc2, "Printer", "Station 1", "Etikett gedruckt"),
    ];

    private static List<LogEntry> Apply(params ColumnFilter[] filters)
    {
        var levels = Enumerable.Repeat(true, Enum.GetValues<LogLevel>().Length).ToArray();
        return new LogFilter { Levels = levels, Columns = filters }.Apply(Entries, CancellationToken.None).Entries;
    }

    [Fact]
    public void Include_exclude_and_contains()
    {
        Assert.Equal(2, Apply(ColumnFilter.Include("Quelle", ["api"])).Count);
        Assert.Equal(["Db", "Printer"], Apply(ColumnFilter.Exclude("Quelle", ["Api"])).Select(e => e.Source));
        Assert.Equal("Printer", Assert.Single(Apply(ColumnFilter.Contains("Nachricht", "GEDRUCKT"))).Source);
    }

    [Fact]
    public void Property_columns_and_empty_values()
    {
        Assert.Equal(2, Apply(ColumnFilter.Include(LogColumns.ForProperty("Station"), ["Station 1"])).Count);
        Assert.Equal(Entries[2], Assert.Single(Apply(ColumnFilter.Include(LogColumns.ForProperty("Station"), [""]))));
    }

    [Fact]
    public void Several_columns_are_combined_with_and()
    {
        var result = Apply(ColumnFilter.Include("PC", ["PC2"]), ColumnFilter.Exclude("Quelle", ["Printer"]));
        Assert.Equal(Entries[2], Assert.Single(result));
    }

    [Fact]
    public void Description_is_short()
    {
        Assert.Equal("Api, Db", ColumnFilter.Include("Quelle", ["Db", "Api"]).Description);
        Assert.Equal("ohne (leer)", ColumnFilter.Exclude("Quelle", [""]).Description);
        Assert.Equal("PC1, PC2 +2", ColumnFilter.Include("PC", ["PC10", "PC2", "PC1", "PC3"]).Description);
        Assert.Equal("enthält „4012“", ColumnFilter.Contains("Nachricht", "4012").Description);
    }

    [Fact]
    public void Natural_sort()
    {
        var sorted = new[] { "PC10", "pc2", "PC1", "Station 12", "Station 3", "" }.OrderBy(x => x, NaturalComparer.Instance);
        Assert.Equal(["", "PC1", "pc2", "PC10", "Station 3", "Station 12"], sorted);
    }

    private static ColumnFilterEditor Editor(ColumnFilter? existing = null) =>
        new("Quelle", [("Api", 10), ("Db", 5), ("Printer", 1)], existing, _ => { }, () => { });

    [Fact]
    public void Editor_builds_exclude_when_few_unchecked_and_include_when_few_checked()
    {
        var editor = Editor();
        Assert.Null(editor.Build());

        editor.Items.Single(i => i.Value == "Printer").IsChecked = false;
        var exclude = editor.Build()!;
        Assert.Equal(ColumnFilterMode.Exclude, exclude.Mode);
        Assert.Equal(["Printer"], exclude.Values);

        editor.Items.Single(i => i.Value == "Db").IsChecked = false;
        var include = editor.Build()!;
        Assert.Equal(ColumnFilterMode.Include, include.Mode);
        Assert.Equal(["Api"], include.Values);
        Assert.Null(editor.AllChecked);
    }

    [Fact]
    public void Editor_search_narrows_list_and_can_become_contains_filter()
    {
        var editor = Editor();
        editor.SearchText = "p";
        Assert.Equal(["Api", "Printer"], editor.Items.Select(i => i.Value));

        editor.AllChecked = false;   // nur die sichtbaren
        Assert.Equal(["Db"], editor.Build()!.Values);

        editor.UseContains = true;
        var contains = editor.Build()!;
        Assert.Equal(ColumnFilterMode.Contains, contains.Mode);
        Assert.Equal("p", contains.Text);
    }

    [Fact]
    public void Editor_restores_existing_filter()
    {
        var editor = Editor(ColumnFilter.Exclude("Quelle", ["Db"]));
        Assert.False(editor.Items.Single(i => i.Value == "Db").IsChecked);
        Assert.True(editor.Items.Single(i => i.Value == "Api").IsChecked);

        var contains = Editor(ColumnFilter.Contains("Quelle", "pi"));
        Assert.True(contains.UseContains);
        Assert.Equal("pi", contains.SearchText);
    }
}
