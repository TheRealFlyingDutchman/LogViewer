namespace LogViewer.Models;

/// <summary>Einheitliche Log-Level aller Formate. Reihenfolge = Schweregrad.</summary>
public enum LogLevel : byte
{
    Unknown,
    Trace,
    Debug,
    Information,
    Warning,
    Error,
    Critical,
}
