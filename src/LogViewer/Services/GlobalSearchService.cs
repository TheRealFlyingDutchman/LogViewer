using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using LogViewer.Configuration;
using LogViewer.Models;

namespace LogViewer.Services;

/// <summary>Ein Treffer der globalen Suche: Zeile in einer (evtl. nicht geladenen) Datei.</summary>
public sealed record SearchHit(LogFileInfo File, int LineNumber, string Text)
{
    public string Machine => File.Machine;
    public string FileName => File.Name;
}

/// <summary>
/// Durchsucht alle Dateien im Ordner zeilenweise, ohne sie zu parsen – schnell und unabhängig davon, was geladen ist.
/// Treffer werden in Paketen gemeldet, damit die Liste live wächst.
/// </summary>
public static class GlobalSearchService
{
    public const int MaxHits = 10_000;
    private const int MaxLineLength = 400;

    public static async Task<(int Hits, bool Truncated)> SearchAsync(IReadOnlyList<LogFileInfo> files, LogFormatsLoadResult config, string query, bool useRegex,
        Action<IReadOnlyList<SearchHit>> report, CancellationToken token)
    {
        var regex = useRegex ? new Regex(query, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1)) : null;
        var total = 0;
        var truncated = false;
        await Parallel.ForEachAsync(files, new ParallelOptions { CancellationToken = token, MaxDegreeOfParallelism = Math.Max(2, Environment.ProcessorCount / 2) }, async (file, ct) =>
        {
            var format = config.FindFormat(file.Name);
            var encoding = format != null && Encodings.TryGet(format.Encoding, out var e) ? e : Encoding.UTF8;
            var batch = new List<SearchHit>();
            try
            {
                using var stream = LogRepository.OpenShared(file.Path);
                using var reader = new StreamReader(stream, encoding, true, 1 << 16);
                var lineNumber = 0;
                while (await reader.ReadLineAsync(ct) is { } line)
                {
                    lineNumber++;
                    var match = regex?.IsMatch(line) ?? line.Contains(query, StringComparison.OrdinalIgnoreCase);
                    if (!match) continue;
                    if (Interlocked.Increment(ref total) > MaxHits) { truncated = true; break; }
                    batch.Add(new SearchHit(file, lineNumber, line.Length > MaxLineLength ? line[..MaxLineLength] + " …" : line));
                    if (batch.Count >= 250) { report(batch); batch = new List<SearchHit>(); }
                }
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
            if (batch.Count > 0) report(batch);
        });
        return (Math.Min(total, MaxHits), truncated);
    }
}
