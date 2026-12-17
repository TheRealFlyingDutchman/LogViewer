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

    public sealed record Result(List<LogEntry> Entries, int[] LevelCounts);

    /// <summary>Filtert; <see cref="Result.LevelCounts"/> zählt je Level die Treffer von Text und Zeit (vor dem Level-Filter).</summary>
    public Result Apply(IReadOnlyList<LogEntry> source, CancellationToken token)
    {
        var regex = Regex;
        var text = string.IsNullOrEmpty(Text) ? null : Text;
        _ = Matcher;   // vor dem parallelen Teil anlegen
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
                if (From is { } from && entry.Timestamp < from) continue;
                if (To is { } to && entry.Timestamp > to) continue;
                if (text != null && !Matches(entry, text, regex)) continue;
                if (!MatchesColumns(entry)) continue;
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

    private bool MatchesColumns(LogEntry entry)
    {
        foreach (var column in Columns)
            if (!column.Matches(entry)) return false;
        return true;
    }

    private Utf8TextMatcher? matcher;
    private Utf8TextMatcher Matcher => matcher ??= new Utf8TextMatcher(Text ?? "");

    /// <summary>Durchsucht Rohtext (alle Spalten inkl. Fortsetzungszeilen) und PC-Namen.</summary>
    private bool Matches(LogEntry entry, string text, Regex? regex) => regex != null
        ? regex.IsMatch(entry.RawText) || regex.IsMatch(entry.Machine)
        : Matcher.IsMatch(entry.RawUtf8) || entry.Machine.Contains(text, StringComparison.OrdinalIgnoreCase);

    /// <summary>Für Live-Nachschub: einzelner Eintrag ohne Zählung.</summary>
    public bool Accepts(LogEntry entry)
    {
        if (!Levels[(int)entry.Level]) return false;
        if (From is { } from && entry.Timestamp < from) return false;
        if (To is { } to && entry.Timestamp > to) return false;
        if (!MatchesColumns(entry)) return false;
        if (string.IsNullOrEmpty(Text)) return true;
        return Matches(entry, Text, Regex);
    }
}
