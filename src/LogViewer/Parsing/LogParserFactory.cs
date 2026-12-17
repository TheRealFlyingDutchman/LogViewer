using System;
using LogViewer.Configuration;

namespace LogViewer.Parsing;

/// <summary>Wählt den Parser zum Formattyp. Ein neuer Formattyp = neue Parser-Klasse + ein case.</summary>
public static class LogParserFactory
{
    public static ILogParser Create(LogFormatDefinition format) => format.Type switch
    {
        LogFormatType.Delimited => new DelimitedLogParser(format),
        LogFormatType.JsonLines => throw new NotSupportedException($"Format \"{format.Name}\": Typ JsonLines wird noch nicht unterstützt."),
        _ => throw new NotSupportedException($"Format \"{format.Name}\": Unbekannter Typ {format.Type}."),
    };
}
