using System;
using System.Collections.Generic;

namespace LogViewer.Models;

/// <summary>Eine Logdatei im geöffneten Ordner. Wird von allen Einträgen der Datei geteilt.</summary>
public sealed class LogFileInfo
{
    public LogFileInfo(string path, string name, string machine, long size, DateTime lastWriteTime, string? formatName, IReadOnlyList<string> propertyNames)
    {
        Path = path;
        Name = name;
        Machine = machine;
        Size = size;
        LastWriteTime = lastWriteTime;
        FormatName = formatName;
        PropertyNames = propertyNames;
    }

    public string Path { get; }
    public string Name { get; }
    /// <summary>PC, von dem die Datei stammt.</summary>
    public string Machine { get; }
    public long Size { get; }
    public DateTime LastWriteTime { get; }
    /// <summary>Name des zugeordneten Formats; null, wenn kein Format passt (Datei wird nicht geparst).</summary>
    public string? FormatName { get; }
    /// <summary>Namen der Zusatzspalten; Index passt zu <see cref="LogEntry.PropertyValues"/>.</summary>
    public IReadOnlyList<string> PropertyNames { get; }

    public bool HasFormat => FormatName != null;
}
