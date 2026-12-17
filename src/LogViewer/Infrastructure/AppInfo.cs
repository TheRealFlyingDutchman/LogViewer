using System.Reflection;

namespace LogViewer.Infrastructure;

/// <summary>Version aus Nerdbank.GitVersioning (version.json + Git-Höhe), z. B. „1.0.12“ und „1.0.12+3f2a1b9c“.</summary>
public static class AppInfo
{
    private static readonly string Informational =
        typeof(AppInfo).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion ?? "0.0.0";

    /// <summary>Kurz: ohne Commit-Kennung.</summary>
    public static string Version => Informational.Split('+')[0];

    /// <summary>Lang: mit Commit-Kennung (für Tooltips/Fehlermeldungen).</summary>
    public static string FullVersion => Informational;
}
