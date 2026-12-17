using System;
using System.Collections.Generic;
using LogViewer.Models;

namespace LogViewer.Parsing;

/// <summary>Rohwert → <see cref="LogLevel"/>: eingebaute tolerante Zuordnungen plus die aus der Konfiguration.</summary>
public sealed class LevelMap
{
    private static readonly Dictionary<string, LogLevel> Defaults = new(StringComparer.OrdinalIgnoreCase)
    {
        ["TRC"] = LogLevel.Trace, ["TRACE"] = LogLevel.Trace, ["VRB"] = LogLevel.Trace, ["VERBOSE"] = LogLevel.Trace,
        ["DBG"] = LogLevel.Debug, ["DEBUG"] = LogLevel.Debug,
        ["INF"] = LogLevel.Information, ["INFO"] = LogLevel.Information, ["INFORMATION"] = LogLevel.Information,
        ["WRN"] = LogLevel.Warning, ["WARN"] = LogLevel.Warning, ["WARNING"] = LogLevel.Warning,
        ["ERR"] = LogLevel.Error, ["ERROR"] = LogLevel.Error,
        ["FTL"] = LogLevel.Critical, ["FATAL"] = LogLevel.Critical, ["CRT"] = LogLevel.Critical, ["CRIT"] = LogLevel.Critical, ["CRITICAL"] = LogLevel.Critical,
    };

    private readonly Dictionary<string, LogLevel> map;
    private readonly Dictionary<string, LogLevel>.AlternateLookup<ReadOnlySpan<char>> lookup;

    public LevelMap(IReadOnlyDictionary<string, string>? custom)
    {
        map = new Dictionary<string, LogLevel>(Defaults, StringComparer.OrdinalIgnoreCase);
        if (custom != null)
            foreach (var (raw, level) in custom)
                map[raw.Trim()] = Enum.Parse<LogLevel>(level, ignoreCase: true);
        lookup = map.GetAlternateLookup<ReadOnlySpan<char>>();
    }

    public LogLevel Map(ReadOnlySpan<char> raw) => lookup.TryGetValue(raw.Trim(), out var level) ? level : LogLevel.Unknown;
}
