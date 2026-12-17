using System.Collections.Generic;
using System.IO;
using LogViewer.Models;

namespace LogViewer.Parsing;

/// <summary>Wandelt den Inhalt einer Logdatei in einheitliche <see cref="LogEntry"/>s um. Ein Parser pro Formattyp.</summary>
public interface ILogParser
{
    /// <param name="reader">Text ab der ersten zu lesenden Zeile.</param>
    /// <param name="file">Datei, zu der die Einträge gehören.</param>
    /// <param name="firstLineNumber">1-basierte Zeilennummer der ersten Zeile von <paramref name="reader"/> (für Live-Nachladen).</param>
    IEnumerable<LogEntry> Parse(TextReader reader, LogFileInfo file, int firstLineNumber = 1);
}
