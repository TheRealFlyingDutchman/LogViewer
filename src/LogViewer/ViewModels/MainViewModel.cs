using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Input;
using System.Windows.Threading;
using LogViewer.Infrastructure;
using LogViewer.Models;
using LogViewer.Services;

namespace LogViewer.ViewModels;

public sealed class MainViewModel : ObservableObject, IDisposable
{
    private readonly LogRepository repository = new();
    private readonly AppSettings settings;
    private readonly Dispatcher dispatcher;
    /// <summary>Serialisiert alle Zugriffe auf das Repository (Laden, Live-Nachlesen, Mergen).</summary>
    private readonly SemaphoreSlim gate = new(1, 1);
    private readonly DispatcherTimer searchDebounce;
    private readonly DispatcherTimer reloadDebounce;
    private readonly DispatcherTimer liveTimer;
    private readonly List<MachineGroupViewModel> groups = new();
    private FileSystemWatcher? watcher;
    private volatile bool liveDirty;
    private volatile bool filesDirty;

    /// <summary>Alle Einträge der angehakten Dateien, zeitlich sortiert (vor dem Filtern).</summary>
    private List<LogEntry> merged = new();
    private LogFilter? currentFilter;
    private CancellationTokenSource? filterCts;
    private CancellationTokenSource? searchCts;

    public MainViewModel(AppSettings settings)
    {
        this.settings = settings;
        dispatcher = Dispatcher.CurrentDispatcher;
        searchDebounce = Debounce(250, () => _ = ApplyFilterAsync());
        reloadDebounce = Debounce(150, () => _ = ReloadAsync());
        liveTimer = new DispatcherTimer(TimeSpan.FromMilliseconds(700), DispatcherPriority.Background, async (_, _) => await LiveTickAsync(), dispatcher);

        Levels = new[]
        {
            new LevelToggleViewModel(LogLevel.Trace, "TRC", OnFilterChanged),
            new LevelToggleViewModel(LogLevel.Debug, "DBG", OnFilterChanged),
            new LevelToggleViewModel(LogLevel.Information, "INF", OnFilterChanged),
            new LevelToggleViewModel(LogLevel.Warning, "WRN", OnFilterChanged),
            new LevelToggleViewModel(LogLevel.Error, "ERR", OnFilterChanged),
            new LevelToggleViewModel(LogLevel.Critical, "FTL", OnFilterChanged),
            new LevelToggleViewModel(LogLevel.Unknown, "?", OnFilterChanged),
        };
        TimeFilter = new TimeFilterViewModel(DataRange);
        TimeFilter.Changed += OnFilterChanged;
        colorByMachine = settings.ColorByMachine;
        fontSize = settings.FontSize;
        live = settings.Live;
        detailsVisible = settings.DetailsVisible;
        sidebarVisible = settings.SidebarVisible;

        OpenFolderCommand = new RelayCommand(OpenFolderDialog);
        ReloadCommand = new RelayCommand(() => OpenFolder(FolderPath!, CheckedPaths()), () => FolderPath != null);
        OpenInExplorerCommand = new RelayCommand(() => OpenWithShell("explorer.exe", $"\"{FolderPath}\""), () => FolderPath != null);
        OpenConfigCommand = new RelayCommand(() => OpenWithShell(ConfigSource!), () => ConfigSource != null);
        ClearSearchCommand = new RelayCommand(() => SearchText = "");
        SearchCommand = new RelayCommand(() => { if (SearchAllLogs) _ = RunGlobalSearchAsync(); else { searchDebounce.Stop(); _ = ApplyFilterAsync(); } });
        CancelSearchCommand = new RelayCommand(() => searchCts?.Cancel(), () => IsSearching);
        AllLevelsCommand = new RelayCommand(() => SetLevels(_ => true));
        OnlyProblemsCommand = new RelayCommand(() => SetLevels(level => level >= LogLevel.Warning));
        ShowOnlySelectedFilesCommand = new RelayCommand(ShowOnlySelectedFiles);
        CheckSelectedCommand = new RelayCommand(() => SetChecked(SelectedFiles(), _ => true));
        UncheckSelectedCommand = new RelayCommand(() => SetChecked(SelectedFiles(), _ => false));
        ToggleSelectedCommand = new RelayCommand(ToggleSelectedChecked);
        UncheckAllCommand = new RelayCommand(() => SetChecked(AllFiles, _ => false));
        CheckTodayCommand = new RelayCommand(() => SetChecked(AllFiles, f => f.Info.LastWriteTime.Date == DateTime.Today));
        RemoveColumnFilterCommand = new RelayCommand(p => { if (p is ColumnFilter filter) SetColumnFilter(filter.Column, null); });
        ClearColumnFiltersCommand = new RelayCommand(() => { ClearColumnFilters(); OnFilterChanged(); }, () => ColumnFilters.Count > 0);
        ToggleDetailsCommand = new RelayCommand(() => DetailsVisible = !DetailsVisible);
        ToggleSidebarCommand = new RelayCommand(() => SidebarVisible = !SidebarVisible);
        ZoomInCommand = new RelayCommand(() => FontSize += 1);
        ZoomOutCommand = new RelayCommand(() => FontSize -= 1);
        ZoomResetCommand = new RelayCommand(() => FontSize = 12);

        if (live) liveTimer.Start();
    }

    // ───────────── Commands ─────────────

    public ICommand OpenFolderCommand { get; }
    public ICommand ReloadCommand { get; }
    public ICommand OpenInExplorerCommand { get; }
    public ICommand OpenConfigCommand { get; }
    public ICommand ClearSearchCommand { get; }
    public ICommand SearchCommand { get; }
    public ICommand CancelSearchCommand { get; }
    public ICommand AllLevelsCommand { get; }
    public ICommand OnlyProblemsCommand { get; }
    public ICommand ShowOnlySelectedFilesCommand { get; }
    public ICommand CheckSelectedCommand { get; }
    public ICommand UncheckSelectedCommand { get; }
    public ICommand ToggleSelectedCommand { get; }
    public ICommand UncheckAllCommand { get; }
    public ICommand CheckTodayCommand { get; }
    public ICommand RemoveColumnFilterCommand { get; }
    public ICommand ClearColumnFiltersCommand { get; }
    public ICommand ToggleDetailsCommand { get; }
    public ICommand ToggleSidebarCommand { get; }
    public ICommand ZoomInCommand { get; }
    public ICommand ZoomOutCommand { get; }
    public ICommand ZoomResetCommand { get; }

    // ───────────── Zustand für die Ansicht ─────────────

    public EntryCollection Entries { get; } = new();
    public ObservableCollection<object> SidebarItems { get; } = new();
    public IReadOnlyList<LevelToggleViewModel> Levels { get; }
    public TimeFilterViewModel TimeFilter { get; }
    public ObservableCollection<string> ConfigErrors { get; } = new();
    public ObservableCollection<SearchHit> SearchHits { get; } = new();
    public ObservableCollection<DetailField> DetailFields { get; } = new();
    /// <summary>Aktive Spaltenfilter (Chips unter der Filterleiste).</summary>
    public ObservableCollection<ColumnFilter> ColumnFilters { get; } = new();
    public bool HasColumnFilters => ColumnFilters.Count > 0;

    /// <summary>Zusatzspalten aller angehakten Dateien (aus den Formaten). Die Ansicht legt dafür Tabellenspalten an.</summary>
    public IReadOnlyList<string> PropertyColumns { get; private set; } = Array.Empty<string>();
    public event Action? PropertyColumnsChanged;
    /// <summary>Die Ansicht markiert damit die Trichter in den Spaltenköpfen.</summary>
    public event Action? ColumnFiltersChanged;
    /// <summary>Bittet die Ansicht, zu einem Eintrag zu scrollen.</summary>
    public event Action<LogEntry>? ScrollToRequested;
    /// <summary>Live: neue Einträge wurden unten angehängt.</summary>
    public event Action? EntriesAppended;

    private ColumnFilterEditor? columnFilterEditor;
    public ColumnFilterEditor? ColumnFilterEditor { get => columnFilterEditor; private set => SetField(ref columnFilterEditor, value); }

    private bool isColumnFilterOpen;
    public bool IsColumnFilterOpen { get => isColumnFilterOpen; set => SetField(ref isColumnFilterOpen, value); }

    private string? folderPath;
    public string? FolderPath { get => folderPath; private set { if (SetField(ref folderPath, value)) OnPropertyChanged(nameof(Title)); } }
    public string Title => FolderPath == null ? "LogViewer" : $"{Path.GetFileName(FolderPath.TrimEnd('\\'))} – LogViewer";
    public string AppVersion => "v" + AppInfo.Version;
    public string AppFullVersion => "LogViewer " + AppInfo.FullVersion;

    private string? configSource;
    public string? ConfigSource { get => configSource; private set => SetField(ref configSource, value); }

    private bool hasConfigErrors;
    public bool HasConfigErrors { get => hasConfigErrors; private set => SetField(ref hasConfigErrors, value); }

    private string searchText = "";
    public string SearchText
    {
        get => searchText;
        set
        {
            if (!SetField(ref searchText, value)) return;
            if (!SearchAllLogs) { searchDebounce.Stop(); searchDebounce.Start(); }
        }
    }

    private bool searchAllLogs;
    /// <summary>false: Suche filtert die Tabelle. true: Enter durchsucht alle Dateien im Ordner.</summary>
    public bool SearchAllLogs
    {
        get => searchAllLogs;
        set
        {
            if (!SetField(ref searchAllLogs, value)) return;
            OnPropertyChanged(nameof(SearchHint));
            OnFilterChanged();
        }
    }
    public string SearchHint => SearchAllLogs ? "In allen Logs suchen … (Enter)" : "Angezeigte Logs filtern … (Strg+F)";

    private bool useRegex;
    public bool UseRegex { get => useRegex; set { if (SetField(ref useRegex, value) && !SearchAllLogs && SearchText.Length > 0) OnFilterChanged(); } }

    private string? searchError;
    public string? SearchError { get => searchError; private set => SetField(ref searchError, value); }

    private bool colorByMachine;
    /// <summary>Zeilen nach PC (true) oder nach Level (false) einfärben.</summary>
    public bool ColorByMachine { get => colorByMachine; set { if (SetField(ref colorByMachine, value)) settings.ColorByMachine = value; } }

    private bool isBusy;
    public bool IsBusy { get => isBusy; private set => SetField(ref isBusy, value); }

    private string busyText = "";
    public string BusyText { get => busyText; private set => SetField(ref busyText, value); }

    private string statusFiles = "Kein Ordner geöffnet";
    public string StatusFiles { get => statusFiles; private set => SetField(ref statusFiles, value); }

    private string statusEntries = "";
    public string StatusEntries { get => statusEntries; private set => SetField(ref statusEntries, value); }

    private string statusMessage = "";
    public string StatusMessage { get => statusMessage; private set => SetField(ref statusMessage, value); }

    private bool live;
    public bool Live
    {
        get => live;
        set
        {
            if (!SetField(ref live, value)) return;
            settings.Live = value;
            if (value) { liveDirty = true; liveTimer.Start(); } else liveTimer.Stop();
        }
    }

    private bool autoScroll = true;
    /// <summary>Live: bei neuen Einträgen ans Ende scrollen.</summary>
    public bool AutoScroll { get => autoScroll; set => SetField(ref autoScroll, value); }

    private double fontSize;
    public double FontSize
    {
        get => fontSize;
        set
        {
            if (!SetField(ref fontSize, Math.Clamp(value, 8, 24))) return;
            settings.FontSize = fontSize;
            OnPropertyChanged(nameof(RowHeight));
        }
    }
    public double RowHeight => Math.Ceiling(FontSize * 1.65);

    private bool detailsVisible;
    public bool DetailsVisible { get => detailsVisible; set { if (SetField(ref detailsVisible, value)) settings.DetailsVisible = value; } }

    private bool sidebarVisible;
    public bool SidebarVisible { get => sidebarVisible; set { if (SetField(ref sidebarVisible, value)) settings.SidebarVisible = value; } }

    private int selectedDetailTab;
    public int SelectedDetailTab { get => selectedDetailTab; set => SetField(ref selectedDetailTab, value); }

    private LogEntry? selectedEntry;
    public LogEntry? SelectedEntry { get => selectedEntry; set { if (SetField(ref selectedEntry, value)) UpdateDetails(); } }
    public string? SelectedException => SelectedEntry?.Exception;
    public string? SelectedRaw => SelectedEntry?.RawText;
    public bool HasSelectedException => !string.IsNullOrEmpty(SelectedEntry?.Exception);

    private bool isSearching;
    public bool IsSearching { get => isSearching; private set => SetField(ref isSearching, value); }

    private string searchStatus = "";
    public string SearchStatus { get => searchStatus; private set => SetField(ref searchStatus, value); }

    private IEnumerable<FileItemViewModel> AllFiles => groups.SelectMany(g => g.Files);
    private List<FileItemViewModel> CheckedFiles => AllFiles.Where(f => f.IsChecked).ToList();
    private List<string> CheckedPaths() => CheckedFiles.Select(f => f.Info.Path).ToList();

    /// <summary>Erster und letzter Zeitstempel der geladenen Daten (Text vor dem ersten Eintrag zählt nicht).</summary>
    private (DateTime First, DateTime Last)? DataRange() =>
        merged.FirstOrDefault(e => e.Timestamp != DateTime.MinValue) is { } first ? (first.Timestamp, merged[^1].Timestamp) : null;

    // ───────────── Ordner & Dateien ─────────────

    private void OpenFolderDialog()
    {
        var dialog = new Microsoft.Win32.OpenFolderDialog { Title = "Log-Ordner öffnen", InitialDirectory = FolderPath ?? settings.LastFolder ?? "" };
        if (dialog.ShowDialog() == true) OpenFolder(dialog.FolderName, null);
    }

    /// <summary>Öffnet einen Ordner. <paramref name="checkedPaths"/> = vorher angehakte Dateien; null → gespeicherte Auswahl bzw. neueste Datei je PC.</summary>
    public void OpenFolder(string folder, IReadOnlyCollection<string>? checkedPaths)
    {
        if (!Directory.Exists(folder)) { StatusMessage = $"Ordner nicht gefunden: {folder}"; return; }
        filterCts?.Cancel();
        searchCts?.Cancel();
        try { repository.Open(folder); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            StatusMessage = $"Ordner kann nicht gelesen werden: {ex.Message}";
            return;
        }
        FolderPath = folder;
        ConfigSource = repository.Config.Source;
        ConfigErrors.Clear();
        foreach (var error in repository.Config.Errors) ConfigErrors.Add(error);
        HasConfigErrors = ConfigErrors.Count > 0;
        SearchHits.Clear();
        SearchStatus = "";

        var sameFolder = string.Equals(settings.LastFolder, folder, StringComparison.OrdinalIgnoreCase);
        BuildSidebar(repository.Files, checkedPaths ?? (sameFolder ? settings.CheckedFiles : null));
        settings.LastFolder = folder;
        settings.AddRecentFolder(folder);
        SetupWatcher(folder);
        _ = ReloadAsync();
    }

    private void BuildSidebar(IReadOnlyList<LogFileInfo> files, IReadOnlyCollection<string>? wanted)
    {
        var wantedSet = wanted == null ? null : new HashSet<string>(wanted, StringComparer.OrdinalIgnoreCase);
        // Gespeicherte Auswahl passt nicht mehr (Dateien rotiert/umbenannt) → Standardauswahl statt leerer Ansicht.
        if (wantedSet != null && !files.Any(f => wantedSet.Contains(f.Path))) wantedSet = null;
        var expanded = groups.ToDictionary(g => g.Name, g => g.IsExpanded, StringComparer.OrdinalIgnoreCase);
        MachineColors.Assign(files.Select(f => f.Machine));
        groups.Clear();
        foreach (var byMachine in files.GroupBy(f => f.Machine, StringComparer.OrdinalIgnoreCase))
        {
            var group = new MachineGroupViewModel(byMachine.Key, RebuildSidebarItems, ScheduleReload);
            if (expanded.TryGetValue(group.Name, out var isExpanded)) group.IsExpanded = isExpanded;
            foreach (var file in byMachine) group.Files.Add(new FileItemViewModel(file, group));
            groups.Add(group);
            // Ohne gespeicherte Auswahl: je PC die neueste lesbare Datei jedes Formats (z. B. App-Log und Scanner-Log von heute).
            var toCheck = wantedSet == null
                ? group.Files.Where(f => f.CanCheck).GroupBy(f => f.Info.FormatName).Select(g => g.MaxBy(f => f.Info.LastWriteTime)!)
                : group.Files.Where(f => wantedSet.Contains(f.Info.Path));
            foreach (var file in toCheck) file.SetChecked(true, notify: false);
        }
        RebuildSidebarItems();
    }

    private void RebuildSidebarItems()
    {
        SidebarItems.Clear();
        foreach (var group in groups)
        {
            SidebarItems.Add(group);
            if (group.IsExpanded) foreach (var file in group.Files) SidebarItems.Add(file);
        }
    }

    /// <summary>Angehakte Dateien haben sich geändert → kurz warten (mehrere Klicks bündeln) und neu laden.</summary>
    private void ScheduleReload()
    {
        reloadDebounce.Stop();
        reloadDebounce.Start();
    }

    private void SetChecked(IEnumerable<FileItemViewModel> files, Func<FileItemViewModel, bool> value)
    {
        foreach (var file in files.ToList()) file.SetChecked(value(file), notify: false);
        ScheduleReload();
    }

    /// <summary>Ausgewählte Dateien (Mehrfachauswahl); ein ausgewählter PC steht für alle seine Dateien.</summary>
    private List<FileItemViewModel> SelectedFiles() =>
        groups.Where(g => g.IsSelected).SelectMany(g => g.Files).Concat(AllFiles.Where(f => f.IsSelected)).Distinct().ToList();

    private void ShowOnlySelectedFiles()
    {
        var selected = SelectedFiles().ToHashSet();
        if (selected.Count > 0) SetChecked(AllFiles, selected.Contains);
    }

    private void ToggleSelectedChecked()
    {
        var selected = SelectedFiles();
        if (selected.Count == 0) return;
        var check = !selected.Where(f => f.CanCheck).All(f => f.IsChecked);
        SetChecked(selected, _ => check);
    }

    // ───────────── Laden ─────────────

    /// <summary>Lädt die angehakten Dateien (fehlende werden geparst), führt sie zusammen und filtert.</summary>
    public async Task ReloadAsync()
    {
        var files = CheckedFiles.Select(f => f.Info).ToList();
        settings.CheckedFiles = files.Select(f => f.Path).ToList();
        var toLoad = files.Count(f => !repository.IsLoaded(f));
        IsBusy = true;
        BusyText = toLoad > 0 ? $"Lade {toLoad} Datei(en) …" : "Aktualisiere …";
        var watch = Stopwatch.StartNew();
        IReadOnlyList<string> errors;
        bool released;
        await gate.WaitAsync();
        try
        {
            errors = await repository.LoadAsync(files, new Progress<int>(done => BusyText = $"Lade Dateien … {done}/{toLoad}"), CancellationToken.None);
            released = repository.Retain(files);
            merged = await Task.Run(() => repository.Merge(files));
        }
        finally { gate.Release(); }

        foreach (var file in AllFiles) file.EntryCount = repository.IsLoaded(file.Info) ? repository.EntriesOf(file.Info).Count : -1;
        UpdatePropertyColumns(files);
        StatusFiles = $"{groups.Count} PCs · {files.Count}/{AllFiles.Count()} Dateien";
        StatusMessage = errors.Count > 0 ? "Fehler beim Lesen: " + string.Join("; ", errors)
            : toLoad > 0 ? $"{toLoad} Datei(en) in {watch.Elapsed.TotalSeconds:0.00} s geladen" : "";
        await ApplyFilterAsync();
        IsBusy = false;

        // Nach dem Laden/Freigeben einmal gründlich aufräumen und freien Speicher an Windows zurückgeben
        // (sonst hält .NET Reserve für Zwischenstände vom Parsen/Filtern im Prozess).
        if (toLoad > 0 || released) await Task.Run(CompactMemory);
    }

    private static void CompactMemory()
    {
        System.Runtime.GCSettings.LargeObjectHeapCompactionMode = System.Runtime.GCLargeObjectHeapCompactionMode.CompactOnce;
        GC.Collect(2, GCCollectionMode.Aggressive, blocking: true, compacting: true);
    }

    private void UpdatePropertyColumns(IEnumerable<LogFileInfo> files)
    {
        var columns = files.SelectMany(f => f.PropertyNames).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        if (columns.SequenceEqual(PropertyColumns, StringComparer.OrdinalIgnoreCase)) return;
        PropertyColumns = columns;
        PropertyColumnsChanged?.Invoke();
    }

    // ───────────── Filtern ─────────────

    private void OnFilterChanged() => _ = ApplyFilterAsync();

    private void SetLevels(Func<LogLevel, bool> enabled)
    {
        foreach (var level in Levels) level.SetEnabledSilently(enabled(level.Level));
        OnFilterChanged();
    }

    private LogFilter BuildFilter()
    {
        var (from, to) = TimeFilter.Selected.Resolve(DateTime.Now);
        var levels = new bool[Enum.GetValues<LogLevel>().Length];
        foreach (var level in Levels) levels[(int)level.Level] = level.IsEnabled;
        return new LogFilter
        {
            Levels = levels,
            Text = SearchAllLogs ? null : SearchText.Trim(),
            UseRegex = UseRegex,
            From = from,
            To = to,
            Columns = ColumnFilters.ToList(),
        };
    }

    public async Task ApplyFilterAsync()
    {
        filterCts?.Cancel();
        var cts = filterCts = new CancellationTokenSource();
        var filter = BuildFilter();
        try { _ = filter.Regex; SearchError = null; }
        catch (ArgumentException ex) { SearchError = "Ungültiger regulärer Ausdruck: " + ex.Message; return; }

        var source = merged;
        LogFilter.Result result;
        try { result = await Task.Run(() => filter.Apply(source, cts.Token), cts.Token); }
        catch (OperationCanceledException) { return; }
        catch (RegexMatchTimeoutException) { SearchError = "Der reguläre Ausdruck ist zu langsam."; return; }
        if (cts.IsCancellationRequested) return;

        currentFilter = filter;
        var previous = SelectedEntry;
        Entries.ReplaceAll(result.Entries);
        foreach (var level in Levels) level.Count = result.LevelCounts[(int)level.Level];
        UpdateStatusEntries();
        if (previous != null && result.Entries.Contains(previous)) { SelectedEntry = previous; ScrollToRequested?.Invoke(previous); }
        else SelectedEntry = null;
    }

    private void UpdateStatusEntries() =>
        StatusEntries = merged.Count == Entries.Count ? $"{merged.Count:N0} Einträge" : $"{Entries.Count:N0} von {merged.Count:N0} Einträgen";

    /// <summary>Alle Filter zurücksetzen (Level, Zeit, Spalten, Text), damit ein bestimmter Eintrag sichtbar wird.</summary>
    private Task ResetFiltersAsync()
    {
        foreach (var level in Levels) level.SetEnabledSilently(true);
        ClearColumnFilters();
        TimeFilter.ResetSilently();
        if (!SearchAllLogs) { searchText = ""; OnPropertyChanged(nameof(SearchText)); }
        return ApplyFilterAsync();
    }

    // ───────────── Spaltenfilter ─────────────

    /// <summary>Werteliste der Spalte über alle geladenen Einträge berechnen und das Popup öffnen.</summary>
    public async Task OpenColumnFilterAsync(string column)
    {
        var getter = LogColumns.Getter(column);
        if (getter == null) return;
        var source = merged;
        var values = await Task.Run(() => source.CountBy(getter, StringComparer.OrdinalIgnoreCase).Select(kv => (kv.Key, kv.Value)).ToList());
        ColumnFilterEditor = new ColumnFilterEditor(column, values, ColumnFilters.FirstOrDefault(f => f.Column == column),
            result => { IsColumnFilterOpen = false; SetColumnFilter(column, result); },
            () => IsColumnFilterOpen = false);
        IsColumnFilterOpen = true;
    }

    /// <summary>Filter einer Spalte setzen (null = entfernen) und neu filtern.</summary>
    private void SetColumnFilter(string column, ColumnFilter? filter)
    {
        var existing = ColumnFilters.FirstOrDefault(f => f.Column == column);
        if (existing != null && filter != null) ColumnFilters[ColumnFilters.IndexOf(existing)] = filter;
        else if (existing != null) ColumnFilters.Remove(existing);
        else if (filter != null) ColumnFilters.Add(filter);
        ColumnFiltersUpdated();
        OnFilterChanged();
    }

    private void ClearColumnFilters()
    {
        if (ColumnFilters.Count == 0) return;
        ColumnFilters.Clear();
        ColumnFiltersUpdated();
    }

    private void ColumnFiltersUpdated()
    {
        OnPropertyChanged(nameof(HasColumnFilters));
        ColumnFiltersChanged?.Invoke();
    }

    // ───────────── Details ─────────────

    private void UpdateDetails()
    {
        DetailFields.Clear();
        if (SelectedEntry is { } entry)
        {
            DetailFields.Add(new("Zeit", entry.Timestamp == DateTime.MinValue ? "–" : entry.Timestamp.ToString("yyyy-MM-dd HH:mm:ss.fff")));
            DetailFields.Add(new("Level", entry.Level.ToString()));
            DetailFields.Add(new("PC", entry.Machine));
            if (!string.IsNullOrEmpty(entry.Source)) DetailFields.Add(new("Quelle", entry.Source));
            if (!string.IsNullOrEmpty(entry.Logger)) DetailFields.Add(new("Logger", entry.Logger));
            if (!string.IsNullOrEmpty(entry.Thread)) DetailFields.Add(new("Thread", entry.Thread));
            for (var i = 0; i < entry.File.PropertyNames.Count && i < entry.PropertyValues.Length; i++)
                DetailFields.Add(new(entry.File.PropertyNames[i], entry.PropertyValues[i]));
            DetailFields.Add(new("Nachricht", entry.Message));
            DetailFields.Add(new("Datei", entry.File.Name));
            DetailFields.Add(new("Zeile", entry.LineNumber.ToString("N0")));
            DetailFields.Add(new("Pfad", entry.File.Path));
            DetailFields.Add(new("Format", entry.File.FormatName ?? ""));
        }
        OnPropertyChanged(nameof(SelectedException));
        OnPropertyChanged(nameof(SelectedRaw));
        OnPropertyChanged(nameof(HasSelectedException));
    }

    // ───────────── Globale Suche ─────────────

    public async Task RunGlobalSearchAsync()
    {
        searchCts?.Cancel();
        var query = SearchText.Trim();
        SearchHits.Clear();
        if (query.Length == 0 || FolderPath == null) { SearchStatus = ""; return; }
        if (UseRegex)
        {
            try { _ = new Regex(query); SearchError = null; }
            catch (ArgumentException ex) { SearchError = "Ungültiger regulärer Ausdruck: " + ex.Message; return; }
        }
        var cts = searchCts = new CancellationTokenSource();
        DetailsVisible = true;
        SelectedDetailTab = 3;
        IsSearching = true;
        SearchStatus = $"Suche „{query}“ in {repository.Files.Count} Dateien …";
        var watch = Stopwatch.StartNew();
        try
        {
            var files = repository.Files.ToList();
            var (hits, truncated) = await Task.Run(() => GlobalSearchService.SearchAsync(files, repository.Config, query, UseRegex,
                batch => dispatcher.BeginInvoke(() => { if (!cts.IsCancellationRequested) foreach (var hit in batch) SearchHits.Add(hit); }), cts.Token));
            SearchStatus = $"{hits:N0} Treffer für „{query}“ in {files.Count} Dateien ({watch.Elapsed.TotalSeconds:0.00} s)"
                + (truncated ? $" – auf {GlobalSearchService.MaxHits:N0} begrenzt" : "");
        }
        catch (OperationCanceledException) { SearchStatus = $"Suche abgebrochen – {SearchHits.Count:N0} Treffer bis dahin."; }
        catch (RegexMatchTimeoutException) { SearchStatus = "Der reguläre Ausdruck ist zu langsam – Suche abgebrochen."; }
        finally { if (searchCts == cts) IsSearching = false; }
    }

    /// <summary>Doppelklick auf einen Treffer: Datei anhaken/laden und zum Eintrag mit dieser Zeile springen.</summary>
    public async Task JumpToHitAsync(SearchHit hit)
    {
        var file = AllFiles.FirstOrDefault(f => string.Equals(f.Info.Path, hit.File.Path, StringComparison.OrdinalIgnoreCase));
        if (file == null) return;
        if (!file.CanCheck) { StatusMessage = $"{file.Name} hat kein passendes Format und kann nicht angezeigt werden."; return; }
        if (!file.IsChecked || !repository.IsLoaded(file.Info))
        {
            file.SetChecked(true, notify: false);
            reloadDebounce.Stop();
            await ReloadAsync();
        }
        var entry = FindByLine(repository.EntriesOf(file.Info), hit.LineNumber);
        if (entry == null) return;
        if (currentFilter != null && !currentFilter.Accepts(entry)) await ResetFiltersAsync();
        SelectedEntry = entry;
        ScrollToRequested?.Invoke(entry);
    }

    /// <summary>Eintrag, der die Zeile enthält (letzter Eintrag mit Startzeile ≤ Zeile).</summary>
    private static LogEntry? FindByLine(IReadOnlyList<LogEntry> entries, int line)
    {
        int low = 0, high = entries.Count - 1;
        LogEntry? best = null;
        while (low <= high)
        {
            var mid = (low + high) / 2;
            if (entries[mid].LineNumber <= line) { best = entries[mid]; low = mid + 1; }
            else high = mid - 1;
        }
        return best;
    }

    // ───────────── Live ─────────────

    private void SetupWatcher(string folder)
    {
        watcher?.Dispose();
        watcher = new FileSystemWatcher(folder) { NotifyFilter = NotifyFilters.Size | NotifyFilters.LastWrite | NotifyFilters.FileName };
        watcher.Changed += (_, _) => liveDirty = true;
        watcher.Created += (_, _) => { filesDirty = true; liveDirty = true; };
        watcher.Deleted += (_, _) => filesDirty = true;
        watcher.Renamed += (_, _) => filesDirty = true;
        watcher.EnableRaisingEvents = true;
    }

    private async Task LiveTickAsync()
    {
        if (!Live || FolderPath == null || IsBusy || (!liveDirty && !filesDirty)) return;
        if (!await gate.WaitAsync(0)) return;
        var rescan = filesDirty;
        filesDirty = liveDirty = false;
        List<LogEntry> appended;
        bool remerged;
        IReadOnlyList<LogFileInfo>? newFiles;
        try
        {
            var files = CheckedFiles.Select(f => f.Info).ToList();
            (appended, remerged, newFiles) = await Task.Run(() =>
            {
                var added = repository.ReadAppended(files, out var rotated);
                return (added, rotated, rescan ? repository.Rescan() : null);
            });
            // Rotation oder neue Einträge älter als das bisherige Ende (andere Datei) → sauber neu zusammenführen.
            if (remerged || (appended.Count > 0 && merged.Count > 0 && appended.Min(e => e.Timestamp) < merged[^1].Timestamp))
            {
                merged = await Task.Run(() => repository.Merge(files));
                remerged = true;
            }
            else
            {
                appended.Sort((a, b) => a.Timestamp.CompareTo(b.Timestamp));
                merged.AddRange(appended);
            }
        }
        finally { gate.Release(); }

        if (newFiles != null) BuildSidebar(newFiles, CheckedPaths());
        foreach (var file in CheckedFiles) file.EntryCount = repository.EntriesOf(file.Info).Count;
        if (remerged) { await ApplyFilterAsync(); return; }
        if (appended.Count == 0 || currentFilter == null) return;

        // Nur die neuen Einträge filtern und anhängen – Auswahl und Scrollposition bleiben erhalten.
        foreach (var entry in appended.Where(currentFilter.MatchesIgnoringLevel))
            Levels.First(l => l.Level == entry.Level).Count++;
        var visible = appended.Where(currentFilter.Accepts).ToList();
        Entries.Append(visible);
        UpdateStatusEntries();
        if (visible.Count > 0) EntriesAppended?.Invoke();
    }

    // ───────────── Hilfen ─────────────

    private DispatcherTimer Debounce(int milliseconds, Action action)
    {
        DispatcherTimer? timer = null;
        timer = new DispatcherTimer(TimeSpan.FromMilliseconds(milliseconds), DispatcherPriority.Background, (_, _) => { timer!.Stop(); action(); }, dispatcher);
        timer.Stop();
        return timer;
    }

    private static void OpenWithShell(string file, string? arguments = null) =>
        Process.Start(new ProcessStartInfo(file) { Arguments = arguments ?? "", UseShellExecute = true });

    public void Dispose()
    {
        watcher?.Dispose();
        liveTimer.Stop();
        filterCts?.Cancel();
        searchCts?.Cancel();
    }
}
