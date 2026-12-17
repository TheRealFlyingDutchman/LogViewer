using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using LogViewer.Configuration;
using LogViewer.Models;

namespace LogViewer.Parsing;

/// <summary>
/// Parser für trennzeichenbasierte Logs (z. B. <c>2026-12-17 12:01:02.123|INF|12|Api|Nachricht</c>).
/// Eine Zeile mit gültigem Zeitstempel beginnt einen Eintrag; alle anderen Zeilen sind Fortsetzungen (<see cref="MultilineMode"/>).
/// </summary>
public sealed class DelimitedLogParser : ILogParser
{
    private enum Role : byte { Ignore, Timestamp, Level, Message, Source, Thread, Logger, Exception, Property }

    private readonly string delimiter;
    private readonly string timestampFormat;
    private readonly MultilineMode multiline;
    private readonly Role[] roles;
    private readonly int[] propertyIndex;
    private readonly int propertyCount;
    private readonly LevelMap levels;
    private readonly StringPool pool = new();

    public DelimitedLogParser(LogFormatDefinition format)
    {
        delimiter = format.Delimiter;
        timestampFormat = format.TimestampFormat;
        multiline = format.Multiline;
        levels = new LevelMap(format.Levels);
        roles = new Role[format.Columns.Count];
        propertyIndex = new int[format.Columns.Count];
        for (var i = 0; i < format.Columns.Count; i++)
        {
            var column = format.Columns[i];
            if (column == LogFormatDefinition.IgnoredColumn) roles[i] = Role.Ignore;
            else if (Enum.TryParse<Role>(column, ignoreCase: true, out var role) && LogFormatDefinition.IsKnownColumn(column)) roles[i] = role;
            else { roles[i] = Role.Property; propertyIndex[i] = propertyCount++; }
        }
    }

    public IEnumerable<LogEntry> Parse(TextReader reader, LogFileInfo file, int firstLineNumber = 1)
    {
        LogEntry? pending = null;
        StringBuilder? continuation = null;
        var lineNumber = firstLineNumber - 1;
        var ranges = new Range[roles.Length];

        while (reader.ReadLine() is { } line)
        {
            lineNumber++;
            var entry = TryParseLine(line, file, lineNumber, ranges);
            if (entry == null)
            {
                if (multiline == MultilineMode.Ignore) continue;
                if (pending == null)
                {
                    // Text vor dem ersten Eintrag geht nicht verloren.
                    if (line.Length == 0) continue;
                    pending = Orphan(line, file, lineNumber);
                    continue;
                }
                (continuation ??= new StringBuilder()).Append('\n').Append(line);
                continue;
            }

            if (pending != null) yield return Complete(pending, continuation);
            continuation?.Clear();
            pending = entry;
        }
        if (pending != null) yield return Complete(pending, continuation);
    }

    private LogEntry? TryParseLine(string line, LogFileInfo file, int lineNumber, Range[] ranges)
    {
        var count = Split(line, ranges);
        DateTime timestamp = default;
        var hasTimestamp = false;
        for (var i = 0; i < count; i++)
        {
            if (roles[i] != Role.Timestamp) continue;
            hasTimestamp = DateTime.TryParseExact(line.AsSpan()[ranges[i]].Trim(), timestampFormat, CultureInfo.InvariantCulture, DateTimeStyles.None, out timestamp);
            break;
        }
        if (!hasTimestamp) return null;

        var level = LogLevel.Unknown;
        int messageStart = 0, messageLength = 0;
        string? exceptionText = null, sourceText = null, threadText = null, loggerText = null;
        var properties = propertyCount == 0 ? LogEntry.NoProperties : new string[propertyCount];
        for (var i = 0; i < roles.Length; i++)
        {
            var value = i < count ? line.AsSpan()[ranges[i]] : ReadOnlySpan<char>.Empty;
            switch (roles[i])
            {
                case Role.Level: level = levels.Map(value); break;
                case Role.Message: (messageStart, messageLength) = TrimmedRange(line, i < count ? ranges[i] : new Range(line.Length, line.Length)); break;
                case Role.Source: sourceText = pool.Get(value.Trim()); break;
                case Role.Thread: threadText = pool.Get(value.Trim()); break;
                case Role.Logger: loggerText = pool.Get(value.Trim()); break;
                case Role.Exception: exceptionText = value.Trim().IsEmpty ? null : value.Trim().ToString(); break;
                case Role.Property: properties[propertyIndex[i]] = pool.Get(value.Trim()); break;
            }
        }
        var entry = new LogEntry
        {
            Timestamp = timestamp, Level = level, Exception = exceptionText,
            Source = sourceText, Thread = threadText, Logger = loggerText, PropertyValues = properties,
            File = file, LineNumber = lineNumber, RawText = line,
        };
        // Nachricht nicht kopieren, sondern als Ausschnitt der Rohzeile merken – in UTF-8-Bytes,
        // bei reinem ASCII (Normalfall) sind Zeichen- und Byte-Positionen gleich.
        if (Ascii.IsValid(line)) entry.SetMessageRange(messageStart, messageLength);
        else entry.SetMessageRange(Encoding.UTF8.GetByteCount(line.AsSpan(0, messageStart)), Encoding.UTF8.GetByteCount(line.AsSpan(messageStart, messageLength)));
        return entry;
    }

    private static (int Start, int Length) TrimmedRange(string line, Range range)
    {
        var (start, length) = range.GetOffsetAndLength(line.Length);
        while (length > 0 && char.IsWhiteSpace(line[start])) { start++; length--; }
        while (length > 0 && char.IsWhiteSpace(line[start + length - 1])) length--;
        return (start, length);
    }

    /// <summary>Teilt in höchstens so viele Teile wie Spalten; die letzte Spalte erhält den Rest der Zeile.</summary>
    private int Split(string line, Range[] ranges)
    {
        var span = line.AsSpan();
        var start = 0;
        var count = 0;
        while (count < ranges.Length - 1)
        {
            var index = span[start..].IndexOf(delimiter.AsSpan(), StringComparison.Ordinal);
            if (index < 0) break;
            ranges[count++] = new Range(start, start + index);
            start += index + delimiter.Length;
        }
        ranges[count++] = new Range(start, line.Length);
        return count;
    }

    private LogEntry Complete(LogEntry entry, StringBuilder? continuation)
    {
        if (continuation == null || continuation.Length == 0) return entry;
        var text = continuation.ToString().TrimEnd('\n', '\r', ' ', '\t');
        if (text.Length == 0) return entry;
        entry.AppendRaw(text);
        var extra = text.TrimStart('\n');
        if (multiline == MultilineMode.AppendToException)
            entry.Exception = entry.Exception == null ? extra : entry.Exception + "\n" + extra;
        else
            entry.Message = entry.Message.Length == 0 ? extra : entry.Message + "\n" + extra;
        return entry;
    }

    private static LogEntry Orphan(string line, LogFileInfo file, int lineNumber) => new()
    {
        Timestamp = DateTime.MinValue, Level = LogLevel.Unknown, Message = line, File = file, LineNumber = lineNumber, RawText = line,
    };

    /// <summary>Teilt gleiche Werte (Quelle, Thread, …) zwischen Einträgen, statt sie pro Zeile neu anzulegen.</summary>
    private sealed class StringPool
    {
        private const int MaxSize = 20_000;
        private readonly HashSet<string> set = new(StringComparer.Ordinal);
        private readonly HashSet<string>.AlternateLookup<ReadOnlySpan<char>> lookup;
        public StringPool() => lookup = set.GetAlternateLookup<ReadOnlySpan<char>>();

        public string Get(ReadOnlySpan<char> value)
        {
            if (value.IsEmpty) return "";
            if (lookup.TryGetValue(value, out var existing)) return existing;
            var text = value.ToString();
            if (set.Count < MaxSize) set.Add(text);
            return text;
        }
    }
}
