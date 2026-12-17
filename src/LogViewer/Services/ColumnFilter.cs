using System;
using System.Collections.Generic;
using System.Linq;
using LogViewer.Models;

namespace LogViewer.Services;

public enum ColumnFilterMode
{
    /// <summary>Nur diese Werte anzeigen.</summary>
    Include,
    /// <summary>Diese Werte ausblenden (neue Werte, z. B. live, bleiben sichtbar).</summary>
    Exclude,
    /// <summary>Wert enthält einen Text (ohne Groß-/Kleinschreibung).</summary>
    Contains,
}

/// <summary>Filter auf eine Spalte – wie der Autofilter in Excel. Unveränderlich; Änderungen erzeugen einen neuen Filter.</summary>
public sealed class ColumnFilter
{
    private readonly Func<LogEntry, string> value;

    private ColumnFilter(string column, ColumnFilterMode mode, IEnumerable<string> values, string? text)
    {
        Column = column;
        Mode = mode;
        Values = new HashSet<string>(values, StringComparer.OrdinalIgnoreCase);
        Text = text;
        value = LogColumns.Getter(column) ?? throw new ArgumentException($"Unbekannte Spalte \"{column}\".", nameof(column));
    }

    public string Column { get; }
    public ColumnFilterMode Mode { get; }
    public IReadOnlySet<string> Values { get; }
    public string? Text { get; }
    public string Label => LogColumns.Label(Column);

    public static ColumnFilter Include(string column, IEnumerable<string> values) => new(column, ColumnFilterMode.Include, values, null);
    public static ColumnFilter Exclude(string column, IEnumerable<string> values) => new(column, ColumnFilterMode.Exclude, values, null);
    public static ColumnFilter Contains(string column, string text) => new(column, ColumnFilterMode.Contains, Array.Empty<string>(), text);

    public bool Matches(LogEntry entry) => Mode switch
    {
        ColumnFilterMode.Include => Values.Contains(value(entry)),
        ColumnFilterMode.Exclude => !Values.Contains(value(entry)),
        _ => value(entry).Contains(Text!, StringComparison.OrdinalIgnoreCase),
    };

    public string ValueOf(LogEntry entry) => value(entry);

    /// <summary>Kurztext für den Chip, z. B. „Api, Db“, „ohne Printer“, „enthält „4012““.</summary>
    public string Description => Mode switch
    {
        ColumnFilterMode.Include => List(Values),
        ColumnFilterMode.Exclude => "ohne " + List(Values),
        _ => $"enthält „{Text}“",
    };

    private static string List(IEnumerable<string> values)
    {
        var sorted = values.Select(v => v.Length == 0 ? "(leer)" : v).OrderBy(v => v, NaturalComparer.Instance).ToList();
        return sorted.Count <= 3 ? string.Join(", ", sorted) : $"{string.Join(", ", sorted.Take(2))} +{sorted.Count - 2}";
    }
}

/// <summary>Sortiert „PC9“ vor „PC10“ und „2“ vor „10“; sonst alphabetisch ohne Groß-/Kleinschreibung.</summary>
public sealed class NaturalComparer : IComparer<string>
{
    public static readonly NaturalComparer Instance = new();

    public int Compare(string? x, string? y)
    {
        if (x == null || y == null) return string.Compare(x, y, StringComparison.OrdinalIgnoreCase);
        int i = 0, j = 0;
        while (i < x.Length && j < y.Length)
        {
            if (char.IsDigit(x[i]) && char.IsDigit(y[j]))
            {
                var si = i; while (i < x.Length && char.IsDigit(x[i])) i++;
                var sj = j; while (j < y.Length && char.IsDigit(y[j])) j++;
                var a = x.AsSpan(si, i - si).TrimStart('0');
                var b = y.AsSpan(sj, j - sj).TrimStart('0');
                if (a.Length != b.Length) return a.Length.CompareTo(b.Length);
                var cmp = a.CompareTo(b, StringComparison.Ordinal);
                if (cmp != 0) return cmp;
                continue;
            }
            var c = char.ToUpperInvariant(x[i]).CompareTo(char.ToUpperInvariant(y[j]));
            if (c != 0) return c;
            i++; j++;
        }
        return (x.Length - i).CompareTo(y.Length - j);
    }
}
