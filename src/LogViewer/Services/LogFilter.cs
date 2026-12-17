using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using LogViewer.Models;

namespace LogViewer.Services;

/// <summary>Filterkriterien; <see cref="Apply"/> läuft im Hintergrund, parallel in Blöcken, Reihenfolge bleibt erhalten.</summary>
public sealed class LogFilter
{
    public required bool[] Levels { get; init; }
    public string? Text { get; init; }
    public bool UseRegex { get; init; }
    public DateTime? From { get; init; }
    public DateTime? To { get; init; }
    /// <summary>Spaltenfilter (UND-verknüpft).</summary>
    public IReadOnlyList<ColumnFilter> Columns { get; init; } = Array.Empty<ColumnFilter>();

    private Regex? regex;
    /// <summary>Kompilierter Suchausdruck (nur bei <see cref="UseRegex"/>); wirft ArgumentException bei ungültigem Muster.</summary>
    public Regex? Regex => UseRegex && !string.IsNullOrEmpty(Text)
        ? regex ??= new Regex(Text, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1))
        : null;

    private Utf8TextMatcher? matcher;
    private Utf8TextMatcher Matcher => matcher ??= new Utf8TextMatcher(Text ?? "");

    public sealed record Result(List<LogEntry> Entries, int[] LevelCounts);

    /// <summary>Filtert; <see cref="Result.LevelCounts"/> zählt je Level alle Treffer der übrigen Filter (für die Zahlen an den Level-Pillen).</summary>
    public Result Apply(IReadOnlyList<LogEntry> source, CancellationToken token)
    {
        _ = Regex; _ = Matcher;   // vor dem parallelen Teil anlegen
        var levelCount = Enum.GetValues<LogLevel>().Length;
        const int chunkSize = 50_000;
        var chunks = (source.Count + chunkSize - 1) / chunkSize;
        var parts = new List<LogEntry>[chunks];
        var counts = new int[chunks][];

        Parallel.For(0, chunks, new ParallelOptions { CancellationToken = token }, chunk =>
        {
            var list = new List<LogEntry>();
            var local = new int[levelCount];
            var end = Math.Min(source.Count, (chunk + 1) * chunkSize);
            for (var i = chunk * chunkSize; i < end; i++)
            {
                var entry = source[i];
                if (!MatchesIgnoringLevel(entry)) continue;
                local[(int)entry.Level]++;
                if (Levels[(int)entry.Level]) list.Add(entry);
            }
            parts[chunk] = list;
            counts[chunk] = local;
        });
        token.ThrowIfCancellationRequested();

        var result = new List<LogEntry>(parts.Sum(p => p.Count));
        foreach (var part in parts) result.AddRange(part);
        var total = new int[levelCount];
        foreach (var local in counts)
            for (var l = 0; l < levelCount; l++) total[l] += local[l];
        return new Result(result, total);
    }

    /// <summary>Einzelner Eintrag, z. B. für Live-Nachschub.</summary>
    public bool Accepts(LogEntry entry) => Levels[(int)entry.Level] && MatchesIgnoringLevel(entry);

    /// <summary>Zeit, Spalten und Text – alles außer dem Level (das zählt getrennt für die Level-Pillen).</summary>
    public bool MatchesIgnoringLevel(LogEntry entry)
    {
        if (From is { } from && entry.Timestamp < from) return false;
        if (To is { } to && entry.Timestamp > to) return false;
        foreach (var column in Columns)
            if (!column.Matches(entry)) return false;
        return string.IsNullOrEmpty(Text) || MatchesText(entry);
    }

    /// <summary>Durchsucht Rohtext (alle Spalten inkl. Fortsetzungszeilen) und PC-Namen.</summary>
    private bool MatchesText(LogEntry entry) => Regex is { } pattern
        ? pattern.IsMatch(entry.RawText) || pattern.IsMatch(entry.Machine)
        : Matcher.IsMatch(entry.RawUtf8) || entry.Machine.Contains(Text!, StringComparison.OrdinalIgnoreCase);
}
