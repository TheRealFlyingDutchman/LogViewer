using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows.Media;
using LogViewer.Infrastructure;
using LogViewer.Models;

namespace LogViewer.ViewModels;

/// <summary>Kopfzeile eines PCs in der Dateiliste (Tri-State: alle / einige / keine Dateien angehakt).</summary>
public sealed class MachineGroupViewModel : ObservableObject
{
    private bool isExpanded = true;
    private bool isSelected;
    private readonly Action expandedChanged;
    private readonly Action checkedChanged;

    /// <param name="expandedChanged">Auf-/Zuklappen → Liste neu aufbauen.</param>
    /// <param name="checkedChanged">Angehakte Dateien geändert → neu laden.</param>
    public MachineGroupViewModel(string name, Action expandedChanged, Action checkedChanged)
    {
        Name = name;
        Brush = MachineColors.Get(name);
        this.expandedChanged = expandedChanged;
        this.checkedChanged = checkedChanged;
    }

    public string Name { get; }
    public SolidColorBrush Brush { get; }
    public List<FileItemViewModel> Files { get; } = new();

    public bool? IsChecked
    {
        get
        {
            var usable = Files.Where(f => f.CanCheck).ToList();
            if (usable.Count == 0 || usable.All(f => !f.IsChecked)) return false;
            return usable.All(f => f.IsChecked) ? true : null;
        }
        set
        {
            // Klick auf "teilweise" → alle an.
            var check = value ?? true;
            foreach (var file in Files.Where(f => f.CanCheck)) file.SetChecked(check, notify: false);
            checkedChanged();
            OnPropertyChanged();
        }
    }

    public bool IsExpanded
    {
        get => isExpanded;
        set { if (SetField(ref isExpanded, value)) expandedChanged(); }
    }

    public bool IsSelected { get => isSelected; set => SetField(ref isSelected, value); }

    public string Summary => $"{Files.Count(f => f.IsChecked)}/{Files.Count}";

    /// <summary>Eine Datei wurde an-/abgehakt.</summary>
    internal void FileCheckedChanged(bool notify)
    {
        OnPropertyChanged(nameof(IsChecked));
        OnPropertyChanged(nameof(Summary));
        if (notify) checkedChanged();
    }
}

/// <summary>Eine Datei in der Dateiliste.</summary>
public sealed class FileItemViewModel : ObservableObject
{
    private bool isChecked;
    private bool isSelected;
    private int entryCount = -1;

    public FileItemViewModel(LogFileInfo info, MachineGroupViewModel group)
    {
        Info = info;
        Group = group;
    }

    public LogFileInfo Info { get; }
    public MachineGroupViewModel Group { get; }
    public string Name => Info.Name;
    public bool CanCheck => Info.HasFormat;
    public string? Warning => Info.HasFormat ? null : "kein Format";
    public string Tooltip => $"{Info.Path}\n{Info.LastWriteTime:dd.MM.yyyy HH:mm:ss} · {SizeText}" + (Info.HasFormat ? $"\nFormat: {Info.FormatName}" : "\nKein Format in LogFormats.json passt zu dieser Datei – sie wird nicht gelesen.");
    public string SizeText => Info.Size switch
    {
        < 1024 => $"{Info.Size} B",
        < 1024 * 1024 => $"{Info.Size / 1024.0:0} KB",
        _ => $"{Info.Size / 1024.0 / 1024.0:0.0} MB",
    };

    public bool IsChecked
    {
        get => isChecked;
        set => SetChecked(value, notify: true);
    }

    public void SetChecked(bool value, bool notify)
    {
        if (!CanCheck) value = false;
        if (!SetField(ref isChecked, value, nameof(IsChecked))) return;
        Group.FileCheckedChanged(notify);
    }

    public bool IsSelected { get => isSelected; set => SetField(ref isSelected, value); }

    /// <summary>Anzahl geparster Einträge; -1 = nicht geladen.</summary>
    public int EntryCount
    {
        get => entryCount;
        set { if (SetField(ref entryCount, value)) OnPropertyChanged(nameof(CountText)); }
    }

    public string CountText => entryCount < 0 ? SizeText : $"{entryCount:N0}";
}

/// <summary>Umschalter für ein Log-Level in der Filterleiste, mit Anzahl.</summary>
public sealed class LevelToggleViewModel : ObservableObject
{
    private bool isEnabled = true;
    private int count;
    private readonly Action changed;

    public LevelToggleViewModel(LogLevel level, string label, Action changed)
    {
        Level = level;
        Label = label;
        this.changed = changed;
    }

    public LogLevel Level { get; }
    public string Label { get; }
    public bool IsEnabled { get => isEnabled; set { if (SetField(ref isEnabled, value)) changed(); } }
    public void SetEnabledSilently(bool value) => SetField(ref isEnabled, value, nameof(IsEnabled));
    public int Count { get => count; set => SetField(ref count, value); }
}

/// <summary>Name/Wert-Zeile in der Detailansicht.</summary>
public sealed record DetailField(string Name, string Value);
