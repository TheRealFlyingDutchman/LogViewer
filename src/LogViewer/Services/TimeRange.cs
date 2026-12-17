using System;
using System.Collections.Generic;
using System.Globalization;

namespace LogViewer.Services;

/// <summary>
/// Zeitraum der Filterleiste: entweder eine Schnellauswahl relativ zu „jetzt“ (letzte Stunde, heute, …)
/// oder ein fester Bereich mit Datum und Uhrzeit. Offene Grenzen sind null.
/// </summary>
public sealed class TimeRange
{
    private readonly Func<DateTime, (DateTime? From, DateTime? To)> resolve;

    private TimeRange(string label, Func<DateTime, (DateTime?, DateTime?)> resolve, bool isCustom = false)
    {
        Label = label;
        this.resolve = resolve;
        IsCustom = isCustom;
    }

    public string Label { get; }
    public bool IsCustom { get; }
    public bool IsAll => ReferenceEquals(this, All);

    /// <summary>Konkrete Grenzen zum Zeitpunkt <paramref name="now"/>.</summary>
    public (DateTime? From, DateTime? To) Resolve(DateTime now) => resolve(now);

    public override string ToString() => Label;

    public static readonly TimeRange All = new("Alles", _ => (null, null));

    public static readonly IReadOnlyList<TimeRange> Presets = new[]
    {
        All,
        Last("Letzte 15 Minuten", TimeSpan.FromMinutes(15)),
        Last("Letzte Stunde", TimeSpan.FromHours(1)),
        Last("Letzte 4 Stunden", TimeSpan.FromHours(4)),
        Last("Letzte 24 Stunden", TimeSpan.FromDays(1)),
        new TimeRange("Heute", now => (now.Date, null)),
        new TimeRange("Gestern", now => (now.Date.AddDays(-1), now.Date.AddTicks(-1))),
        Last("Letzte 7 Tage", TimeSpan.FromDays(7)),
    };

    private static TimeRange Last(string label, TimeSpan span) => new(label, now => (now - span, null));

    /// <summary>Fester Bereich; eine Grenze darf offen (null) sein.</summary>
    public static TimeRange Custom(DateTime? from, DateTime? to) => new(Describe(from, to), _ => (from, to), isCustom: true);

    /// <summary>„17.12. 08:00 – 12:30“, „ab 17.12.2026 08:00“, „bis …“.</summary>
    public static string Describe(DateTime? from, DateTime? to)
    {
        var culture = CultureInfo.GetCultureInfo("de-DE");
        string Date(DateTime value) => value.ToString(value.Year != DateTime.Now.Year ? "dd.MM.yyyy" : "dd.MM.", culture);
        string Full(DateTime value, bool isEnd) => $"{Date(value)} {FormatTime(value, isEnd)}";

        return (from, to) switch
        {
            ({ } f, { } t) when f.Date == t.Date => $"{Full(f, false)} – {FormatTime(t, true)}",
            ({ } f, { } t) => $"{Full(f, false)} – {Full(t, true)}",
            ({ } f, null) => $"ab {Full(f, false)}",
            (null, { } t) => $"bis {Full(t, true)}",
            _ => "Alles",
        };
    }

    /// <summary>
    /// Uhrzeit kurz: „08:30“, mit Sekunden nur wenn nötig. Ein inklusives Ende wie 12:30:59.9999999
    /// (so wird „bis 12:30“ gespeichert) wird wieder als „12:30“ angezeigt.
    /// </summary>
    public static string FormatTime(DateTime value, bool isEnd)
    {
        if (isEnd && value.Ticks % TimeSpan.TicksPerSecond == TimeSpan.TicksPerSecond - 1)
        {
            var start = value.AddTicks(1 - TimeSpan.TicksPerSecond);   // Beginn der letzten Sekunde
            return start.Second == 59 ? start.ToString("HH:mm", CultureInfo.InvariantCulture) : start.ToString("HH:mm:ss", CultureInfo.InvariantCulture);
        }
        return value.ToString(value.Second != 0 || value.Millisecond != 0 ? "HH:mm:ss" : "HH:mm", CultureInfo.InvariantCulture);
    }

    /// <summary>Uhrzeit „8“, „8:30“, „08:30:15“ oder „0830“ lesen.</summary>
    public static bool TryParseTime(string? text, out TimeSpan time)
    {
        time = default;
        text = text?.Trim();
        if (string.IsNullOrEmpty(text)) return false;
        string[] formats = { @"h\:mm", @"hh\:mm", @"h\:mm\:ss", @"hh\:mm\:ss", "hhmm", "%h", "hh" };
        if (!TimeSpan.TryParseExact(text, formats, CultureInfo.InvariantCulture, out time)) return false;
        return time >= TimeSpan.Zero && time < TimeSpan.FromDays(1);
    }
}
