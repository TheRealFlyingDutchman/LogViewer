using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;

namespace LogViewer.Services;

/// <summary>Benutzereinstellungen in %LocalAppData%\LogViewer\settings.json. Vorlage: GitProjectMonitor.MonitorSettings.</summary>
public sealed class AppSettings
{
    public string? LastFolder { get; set; }
    public List<string> RecentFolders { get; set; } = new();
    /// <summary>Angehakte Dateien (Pfade) – werden beim nächsten Öffnen wiederhergestellt.</summary>
    public List<string> CheckedFiles { get; set; } = new();
    public double FontSize { get; set; } = 12;
    public bool Live { get; set; } = true;
    /// <summary>true: Zeilen in der Farbe ihres PCs tönen; false: nach Level (Warnung gelb, Fehler rot).</summary>
    public bool ColorByMachine { get; set; } = true;
    public bool DetailsVisible { get; set; } = true;
    public bool SidebarVisible { get; set; } = true;
    public double SidebarWidth { get; set; } = 250;
    public double DetailsHeight { get; set; } = 230;
    public double WindowLeft { get; set; } = double.NaN;
    public double WindowTop { get; set; } = double.NaN;
    public double WindowWidth { get; set; } = 1400;
    public double WindowHeight { get; set; } = 850;
    public bool WindowMaximized { get; set; }
    /// <summary>Spalten nach Überschrift: Sichtbarkeit, Breite, Position.</summary>
    public Dictionary<string, ColumnSetting> Columns { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    public static string SettingsPath => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "LogViewer", "settings.json");

    public static AppSettings Load()
    {
        try
        {
            if (!File.Exists(SettingsPath)) return new();
            var value = JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(SettingsPath)) ?? new();
            value.RecentFolders ??= new();
            value.CheckedFiles ??= new();
            value.Columns = new(value.Columns ?? new(), StringComparer.OrdinalIgnoreCase);
            value.FontSize = Math.Clamp(value.FontSize, 8, 24);
            return value;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            return new();
        }
    }

    public void Save()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(SettingsPath)!);
            File.WriteAllText(SettingsPath + ".tmp", JsonSerializer.Serialize(this, new JsonSerializerOptions { WriteIndented = true }));
            File.Move(SettingsPath + ".tmp", SettingsPath, true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    public void AddRecentFolder(string folder)
    {
        RecentFolders.RemoveAll(f => string.Equals(f, folder, StringComparison.OrdinalIgnoreCase));
        RecentFolders.Insert(0, folder);
        if (RecentFolders.Count > 8) RecentFolders.RemoveRange(8, RecentFolders.Count - 8);
    }
}

public sealed class ColumnSetting
{
    public bool Visible { get; set; } = true;
    public double Width { get; set; }
    public int DisplayIndex { get; set; } = -1;
}
