using System.Text;
using LogViewer.Configuration;
using LogViewer.Models;
using LogViewer.Services;

namespace LogViewer.Tests;

/// <summary>Repository, Filter und globale Suche gegen echte Dateien in einem Temp-Ordner.</summary>
public sealed class LogRepositoryTests : IDisposable
{
    private readonly string folder = Path.Combine(Path.GetTempPath(), "LogViewerTests_" + Guid.NewGuid().ToString("N"));

    private const string Config = """
        {
          "formats": [
            { "name": "App", "filePatterns": [ "*_app.log" ], "columns": [ "Timestamp", "Level", "Message" ],
              "timestampFormat": "yyyy-MM-dd HH:mm:ss", "multiline": "AppendToException" }
          ]
        }
        """;

    public LogRepositoryTests()
    {
        Directory.CreateDirectory(folder);
        File.WriteAllText(Path.Combine(folder, LogFormatsLoader.FileName), Config);
        Write("PC1_app.log", "2026-12-17 10:00:00|INF|a1", "2026-12-17 10:00:02|ERR|a2", "System.Exception: kaputt", "2026-12-17 10:00:04|WRN|a3");
        Write("PC2_app.log", "2026-12-17 10:00:01|INF|b1", "2026-12-17 10:00:03|DBG|b2");
        Write("PC3_notes.txt", "kein Format");
    }

    public void Dispose()
    {
        try { Directory.Delete(folder, true); } catch (IOException) { }
    }

    private void Write(string name, params string[] lines) => File.WriteAllText(Path.Combine(folder, name), string.Join("\n", lines) + "\n");
    private void Append(string name, params string[] lines) => File.AppendAllText(Path.Combine(folder, name), string.Join("\n", lines) + "\n");

    private async Task<LogRepository> OpenAndLoadAsync()
    {
        var repository = new LogRepository();
        repository.Open(folder);
        Assert.True(repository.Config.IsValid, string.Join("\n", repository.Config.Errors));
        Assert.Empty(await repository.LoadAsync(repository.Files, null, CancellationToken.None));
        return repository;
    }

    [Fact]
    public void Open_lists_files_with_machine_and_format()
    {
        var repository = new LogRepository();
        repository.Open(folder);

        Assert.Equal(3, repository.Files.Count);
        Assert.DoesNotContain(repository.Files, f => f.Name == LogFormatsLoader.FileName);
        var notes = repository.Files.Single(f => f.Name == "PC3_notes.txt");
        Assert.False(notes.HasFormat);
        Assert.Equal("PC3", notes.Machine);
        Assert.Equal("App", repository.Files.Single(f => f.Name == "PC1_app.log").FormatName);
    }

    [Fact]
    public async Task Merge_interleaves_files_by_time()
    {
        var repository = await OpenAndLoadAsync();

        var merged = repository.Merge(repository.Files);

        Assert.Equal(["a1", "b1", "a2", "b2", "a3"], merged.Select(e => e.Message));
        Assert.Equal("System.Exception: kaputt", merged[2].Exception);
        Assert.Equal(["PC1", "PC2", "PC1", "PC2", "PC1"], merged.Select(e => e.Machine));
    }

    [Fact]
    public async Task ReadAppended_reads_only_new_lines_and_attaches_continuations()
    {
        var repository = await OpenAndLoadAsync();
        var pc1 = repository.Files.Single(f => f.Name == "PC1_app.log");

        Append("PC1_app.log", "   at Foo.Bar()", "2026-12-17 10:00:05|INF|a4");
        var added = repository.ReadAppended([pc1], out var reloaded);

        Assert.False(reloaded);
        var entry = Assert.Single(added);
        Assert.Equal("a4", entry.Message);
        Assert.Equal(6, entry.LineNumber);
        var entries = repository.EntriesOf(pc1);
        Assert.Equal(4, entries.Count);
        Assert.Equal("   at Foo.Bar()", entries[2].Exception);
        Assert.Empty(repository.ReadAppended([pc1], out _));
    }

    [Fact]
    public async Task ReadAppended_reloads_rotated_file()
    {
        var repository = await OpenAndLoadAsync();
        var pc2 = repository.Files.Single(f => f.Name == "PC2_app.log");

        Write("PC2_app.log", "2026-12-17 11:00:00|INF|neu");
        repository.ReadAppended([pc2], out var reloaded);

        Assert.True(reloaded);
        Assert.Equal("neu", Assert.Single(repository.EntriesOf(pc2)).Message);
    }

    [Fact]
    public async Task Filter_by_level_and_text_counts_levels()
    {
        var repository = await OpenAndLoadAsync();
        var merged = repository.Merge(repository.Files);
        var levels = new bool[Enum.GetValues<LogLevel>().Length];
        levels[(int)LogLevel.Error] = true;
        levels[(int)LogLevel.Warning] = true;

        var result = new LogFilter { Levels = levels }.Apply(merged, CancellationToken.None);
        Assert.Equal(["a2", "a3"], result.Entries.Select(e => e.Message));
        Assert.Equal(2, result.LevelCounts[(int)LogLevel.Information]);

        Array.Fill(levels, true);
        var text = new LogFilter { Levels = levels, Text = "KAPUTT" }.Apply(merged, CancellationToken.None);
        Assert.Equal("a2", Assert.Single(text.Entries).Message);

        var machine = new LogFilter { Levels = levels, Text = "pc2" }.Apply(merged, CancellationToken.None);
        Assert.Equal(2, machine.Entries.Count);

        var regex = new LogFilter { Levels = levels, Text = "^2026.*\\|(b1|a3)$", UseRegex = true }.Apply(merged, CancellationToken.None);
        Assert.Equal(["b1", "a3"], regex.Entries.Select(e => e.Message));
    }

    [Fact]
    public async Task Global_search_finds_lines_in_all_files_including_unloaded()
    {
        var repository = new LogRepository();
        repository.Open(folder);
        var hits = new List<SearchHit>();

        var (count, truncated) = await GlobalSearchService.SearchAsync(repository.Files, repository.Config, "a2", false, batch => { lock (hits) hits.AddRange(batch); }, CancellationToken.None);

        Assert.Equal(1, count);
        Assert.False(truncated);
        var hit = Assert.Single(hits);
        Assert.Equal("PC1_app.log", hit.FileName);
        Assert.Equal(2, hit.LineNumber);

        hits.Clear();
        await GlobalSearchService.SearchAsync(repository.Files, repository.Config, "format", false, batch => { lock (hits) hits.AddRange(batch); }, CancellationToken.None);
        Assert.Equal("PC3_notes.txt", Assert.Single(hits).FileName);
    }

    [Fact]
    public async Task Large_file_parses_quickly()
    {
        // ~10 MB, wie die größten echten Logs.
        var path = Path.Combine(folder, "BIG_app.log");
        var text = new StringBuilder();
        var start = new DateTime(2026, 12, 17, 6, 0, 0);
        for (var i = 0; i < 130_000; i++)
            text.Append(start.AddMilliseconds(i * 300).ToString("yyyy-MM-dd HH:mm:ss")).Append("|INF|Request GET /api/orders/12345 beantwortet in 42 ms\n");
        File.WriteAllText(path, text.ToString());
        var repository = new LogRepository();
        repository.Open(folder);
        var big = repository.Files.Single(f => f.Name == "BIG_app.log");

        var watch = System.Diagnostics.Stopwatch.StartNew();
        await repository.LoadAsync([big], null, CancellationToken.None);
        watch.Stop();

        Assert.Equal(130_000, repository.EntriesOf(big).Count);
        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(3), $"Parsen dauerte {watch.Elapsed.TotalSeconds:0.00} s");
    }
}
