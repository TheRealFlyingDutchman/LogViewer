using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using LogViewer.Configuration;
using LogViewer.Models;
using LogViewer.Parsing;

namespace LogViewer.Services;

/// <summary>
/// Kennt den geöffneten Ordner, ordnet Dateien ihren Formaten zu, parst sie bei Bedarf (mit Cache) und
/// liest bei Live-Betrieb nur angehängte Bytes nach.
/// </summary>
public sealed class LogRepository
{
    /// <summary>Dateiendungen, die immer gelistet werden – auch ohne passendes Format (dann mit Hinweis).</summary>
    private static readonly string[] AlwaysListed = { "*.log", "*.txt" };

    private readonly ConcurrentDictionary<string, CachedFile> cache = new(StringComparer.OrdinalIgnoreCase);

    public string? Folder { get; private set; }
    public LogFormatsLoadResult Config { get; private set; } = new(null, Array.Empty<LogFormatDefinition>(), Array.Empty<string>());
    public IReadOnlyList<LogFileInfo> Files { get; private set; } = Array.Empty<LogFileInfo>();

    /// <summary>Lädt LogFormats.json und listet die Dateien (ohne sie zu parsen).</summary>
    public void Open(string folder)
    {
        // Auch beim erneuten Öffnen desselben Ordners: die Konfiguration kann sich geändert haben.
        cache.Clear();
        Folder = folder;
        Config = LogFormatsLoader.LoadForFolder(folder);
        Files = ScanFiles();
    }

    /// <summary>Liest nur die Dateiliste neu (z. B. wenn im Live-Betrieb neue Dateien entstehen).</summary>
    public IReadOnlyList<LogFileInfo> Rescan() => Files = ScanFiles();

    private List<LogFileInfo> ScanFiles()
    {
        if (Folder == null || !Directory.Exists(Folder)) return new();
        var patterns = Config.Formats.SelectMany(f => f.FilePatterns).Concat(AlwaysListed).Distinct(StringComparer.OrdinalIgnoreCase);
        var paths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var pattern in patterns)
            foreach (var path in Directory.EnumerateFiles(Folder, pattern, SearchOption.TopDirectoryOnly))
                paths.Add(path);

        var files = new List<LogFileInfo>();
        foreach (var path in paths)
        {
            var name = Path.GetFileName(path);
            if (string.Equals(name, LogFormatsLoader.FileName, StringComparison.OrdinalIgnoreCase)) continue;
            var info = new FileInfo(path);
            if (!info.Exists) continue;
            var format = Config.FindFormat(name);
            files.Add(new LogFileInfo(path, name, MachineName.FromFileName(name, format?.MachinePattern), info.Length, info.LastWriteTime,
                format?.Name, format?.GetPropertyColumns() ?? new List<string>()));
        }
        return files.OrderBy(f => f.Machine, StringComparer.OrdinalIgnoreCase).ThenByDescending(f => f.LastWriteTime).ToList();
    }

    public LogFormatDefinition? FormatOf(LogFileInfo file) => file.FormatName == null ? null : Config.Formats.FirstOrDefault(f => f.Name == file.FormatName);

    public bool IsLoaded(LogFileInfo file) => cache.ContainsKey(file.Path);

    /// <summary>Gibt geparste Dateien frei, die nicht mehr angezeigt werden – Speicher wächst nicht mit jeder je angehakten Datei.</summary>
    /// <returns>true, wenn etwas freigegeben wurde.</returns>
    public bool Retain(IEnumerable<LogFileInfo> keep)
    {
        var keepPaths = new HashSet<string>(keep.Select(f => f.Path), StringComparer.OrdinalIgnoreCase);
        var removed = false;
        foreach (var path in cache.Keys)
            if (!keepPaths.Contains(path)) removed |= cache.TryRemove(path, out _);
        return removed;
    }

    public IReadOnlyList<LogEntry> EntriesOf(LogFileInfo file) => cache.TryGetValue(file.Path, out var cached) ? cached.Entries : Array.Empty<LogEntry>();

    /// <summary>Parst alle noch nicht geladenen Dateien parallel. Fehler je Datei werden gesammelt, nicht geworfen.</summary>
    public async Task<IReadOnlyList<string>> LoadAsync(IReadOnlyList<LogFileInfo> files, IProgress<int>? progress, CancellationToken token)
    {
        var errors = new ConcurrentBag<string>();
        var done = 0;
        await Parallel.ForEachAsync(files.Where(f => f.HasFormat && !IsLoaded(f)), new ParallelOptions { CancellationToken = token, MaxDegreeOfParallelism = Environment.ProcessorCount },
            (file, ct) =>
            {
                try { cache[file.Path] = ReadFile(file, ct); }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or DecoderFallbackException)
                {
                    errors.Add($"{file.Name}: {ex.Message}");
                }
                progress?.Report(Interlocked.Increment(ref done));
                return ValueTask.CompletedTask;
            });
        return errors.ToList();
    }

    private CachedFile ReadFile(LogFileInfo file, CancellationToken token)
    {
        var format = FormatOf(file)!;
        using var stream = OpenShared(file.Path);
        using var reader = new StreamReader(stream, Encodings.Get(format.Encoding), detectEncodingFromByteOrderMarks: true, bufferSize: 1 << 16);
        var entries = new List<LogEntry>((int)Math.Min(file.Size / 100, 2_000_000));
        var lines = 0;
        foreach (var entry in LogParserFactory.Create(format).Parse(reader, file))
        {
            entries.Add(entry);
            if ((entries.Count & 0x3FFF) == 0) token.ThrowIfCancellationRequested();
        }
        if (entries.Count > 0) lines = LastLineOf(entries[^1]);
        return new CachedFile(entries, stream.Length, lines, format.Multiline);
    }

    /// <summary>
    /// Live: liest für geladene Dateien nur neu angehängte Bytes. Liefert die neuen Einträge.
    /// Ist eine Datei kleiner geworden (Rotation), wird sie komplett neu gelesen; <paramref name="reloaded"/> meldet das.
    /// </summary>
    public List<LogEntry> ReadAppended(IEnumerable<LogFileInfo> files, out bool reloaded)
    {
        reloaded = false;
        var result = new List<LogEntry>();
        foreach (var file in files)
        {
            if (!cache.TryGetValue(file.Path, out var cached)) continue;
            long length;
            try { length = new FileInfo(file.Path).Length; }
            catch (IOException) { continue; }
            if (length == cached.Offset) continue;
            if (length < cached.Offset)
            {
                cache.TryRemove(file.Path, out _);
                try { cache[file.Path] = ReadFile(file, CancellationToken.None); reloaded = true; }
                catch (IOException) { }
                continue;
            }
            try { result.AddRange(ReadTail(file, cached)); }
            catch (IOException) { }
        }
        return result;
    }

    private List<LogEntry> ReadTail(LogFileInfo file, CachedFile cached)
    {
        var format = FormatOf(file)!;
        using var stream = OpenShared(file.Path);
        stream.Seek(cached.Offset, SeekOrigin.Begin);
        using var reader = new StreamReader(stream, Encodings.Get(format.Encoding), detectEncodingFromByteOrderMarks: false, bufferSize: 1 << 16);
        var added = new List<LogEntry>();
        foreach (var entry in LogParserFactory.Create(format).Parse(reader, file, cached.LastLine + 1))
        {
            // Fortsetzungszeilen (z. B. Stacktrace) am Anfang des neuen Blocks gehören zum letzten bekannten Eintrag.
            if (entry.Timestamp == DateTime.MinValue && added.Count == 0 && cached.Entries.Count > 0)
            {
                AppendContinuation(cached.Entries[^1], entry.RawText, cached.Multiline);
                continue;
            }
            added.Add(entry);
        }
        cached.Entries.AddRange(added);
        cached.Offset = stream.Length;
        if (cached.Entries.Count > 0) cached.LastLine = LastLineOf(cached.Entries[^1]);
        return added;
    }

    private static void AppendContinuation(LogEntry entry, string text, MultilineMode mode)
    {
        if (mode == MultilineMode.Ignore) return;
        entry.AppendRaw("\n" + text);
        if (mode == MultilineMode.AppendToException) entry.Exception = entry.Exception == null ? text : entry.Exception + "\n" + text;
        else entry.Message += "\n" + text;
    }

    private static int LastLineOf(LogEntry entry) => entry.LineNumber + entry.RawUtf8.Count((byte)'\n');

    public static FileStream OpenShared(string path) =>
        new(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 1 << 16, FileOptions.SequentialScan);

    /// <summary>Führt die zeitlich sortierten Einträge mehrerer Dateien zu einer Liste zusammen (k-Wege-Merge).</summary>
    public IReadOnlyList<LogEntry> Merge(IEnumerable<LogFileInfo> files)
    {
        var lists = files.Select(EntriesOf).Where(l => l.Count > 0).ToList();
        if (lists.Count == 0) return Array.Empty<LogEntry>();
        if (lists.Count == 1) return lists[0].ToList();

        var result = new List<LogEntry>(lists.Sum(l => l.Count));
        var queue = new PriorityQueue<(int List, int Index), (DateTime Time, int List)>();
        for (var i = 0; i < lists.Count; i++) queue.Enqueue((i, 0), (lists[i][0].Timestamp, i));
        while (queue.TryDequeue(out var item, out _))
        {
            var list = lists[item.List];
            result.Add(list[item.Index]);
            var next = item.Index + 1;
            if (next < list.Count) queue.Enqueue((item.List, next), (list[next].Timestamp, item.List));
        }
        return result;
    }

    private sealed class CachedFile
    {
        public CachedFile(List<LogEntry> entries, long offset, int lastLine, MultilineMode multiline)
        {
            Entries = entries; Offset = offset; LastLine = lastLine; Multiline = multiline;
        }
        public List<LogEntry> Entries { get; }
        public long Offset { get; set; }
        public int LastLine { get; set; }
        public MultilineMode Multiline { get; }
    }
}
