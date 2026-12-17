using System;
using System.Collections;
using System.Collections.Generic;
using System.ComponentModel;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using LogViewer.Infrastructure;
using LogViewer.Models;
using LogViewer.Services;
using LogViewer.ViewModels;

namespace LogViewer;

/// <summary>
/// Code-Behind nur für reine Ansichtslogik: Spaltenverwaltung, Kopieren aus Tabelle/Details,
/// Scrollen, Zoom, Fenster-/Splitterzustand und Schließen in den Tray.
/// </summary>
public partial class MainWindow : Window
{
    private const string PropertyTagPrefix = "prop:";
    private readonly MainViewModel viewModel;
    private readonly AppSettings settings;
    private DataGridColumn? contextColumn;
    private LogEntry? contextEntry;

    public MainWindow(MainViewModel viewModel, AppSettings settings)
    {
        InitializeComponent();
        this.viewModel = viewModel;
        this.settings = settings;
        DataContext = viewModel;

        RestoreWindow();
        WrapColumnHeaders();
        ApplyColumnSettings();
        ApplySidebarVisibility();
        ApplyDetailsVisibility();
        ApplyColorMode();

        viewModel.PropertyChanged += ViewModel_PropertyChanged;
        viewModel.PropertyColumnsChanged += RebuildPropertyColumns;
        viewModel.ColumnFiltersChanged += UpdateColumnFilterMarks;
        Grid.AddHandler(System.Windows.Controls.Primitives.ButtonBase.ClickEvent, new RoutedEventHandler(Grid_HeaderButtonClick));
        UpdateColumnFilterMarks();
        viewModel.ScrollToRequested += entry => Dispatcher.BeginInvoke(() => { Grid.ScrollIntoView(entry); });
        viewModel.EntriesAppended += OnEntriesAppended;
        viewModel.Entries.CollectionChanged += (_, _) => UpdateEmptyHint();

        PreviewMouseWheel += Window_PreviewMouseWheel;
        PreviewKeyDown += Window_PreviewKeyDown;
        Grid.PreviewMouseRightButtonDown += Grid_PreviewMouseRightButtonDown;
        Grid.ContextMenuOpening += (_, _) => CopyCellMenu.IsEnabled = contextColumn != null && contextEntry != null;
        // ElementName-Bindungen greifen im Popup nicht zuverlässig (eigener Baum) – Ziel direkt setzen.
        TimePopup.PlacementTarget = TimeButton;
    }

    /// <summary>true, wenn die App wirklich beendet wird (sonst schließt das Fenster nur in den Tray).</summary>
    public bool AllowClose { get; set; }

    // ───────────── Fenster, Splitter, Sichtbarkeit ─────────────

    private void RestoreWindow()
    {
        // Nie größer als der Arbeitsbereich (bei 200 % Skalierung hat ein 1440p-Monitor nur ~720 Punkte Höhe).
        var work = SystemParameters.WorkArea;
        Width = Math.Min(settings.WindowWidth, work.Width);
        Height = Math.Min(settings.WindowHeight, work.Height);
        if (!double.IsNaN(settings.WindowLeft) && !double.IsNaN(settings.WindowTop)
            && settings.WindowLeft >= SystemParameters.VirtualScreenLeft && settings.WindowTop >= SystemParameters.VirtualScreenTop
            && settings.WindowLeft < SystemParameters.VirtualScreenLeft + SystemParameters.VirtualScreenWidth - 100
            && settings.WindowTop < SystemParameters.VirtualScreenTop + SystemParameters.VirtualScreenHeight - 100
            && settings.WindowTop + Height <= SystemParameters.VirtualScreenTop + SystemParameters.VirtualScreenHeight)
        {
            WindowStartupLocation = WindowStartupLocation.Manual;
            Left = settings.WindowLeft;
            Top = settings.WindowTop;
        }
        else WindowStartupLocation = WindowStartupLocation.CenterScreen;
        if (settings.WindowMaximized) WindowState = WindowState.Maximized;
    }

    public void SaveState()
    {
        if (WindowState == WindowState.Normal)
        {
            settings.WindowLeft = Left; settings.WindowTop = Top;
            settings.WindowWidth = Width; settings.WindowHeight = Height;
        }
        settings.WindowMaximized = WindowState == WindowState.Maximized;
        if (viewModel.SidebarVisible && SidebarColumn.ActualWidth > 50) settings.SidebarWidth = SidebarColumn.ActualWidth;
        if (viewModel.DetailsVisible && DetailsRow.ActualHeight > 50) settings.DetailsHeight = DetailsRow.ActualHeight;
        SaveColumnSettings();
        settings.Save();
    }

    private void ViewModel_PropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        switch (e.PropertyName)
        {
            case nameof(MainViewModel.SidebarVisible): ApplySidebarVisibility(); break;
            case nameof(MainViewModel.DetailsVisible): ApplyDetailsVisibility(); break;
            case nameof(MainViewModel.FolderPath): UpdateEmptyHint(); break;
            case nameof(MainViewModel.ColorByMachine): ApplyColorMode(); break;
            case nameof(MainViewModel.HasTimeFilter): UpdateColumnFilterMarks(); break;
        }
    }

    private void ApplySidebarVisibility()
    {
        if (!viewModel.SidebarVisible && SidebarColumn.ActualWidth > 50) settings.SidebarWidth = SidebarColumn.ActualWidth;
        var visible = viewModel.SidebarVisible;
        Sidebar.Visibility = SidebarSplitter.Visibility = visible ? Visibility.Visible : Visibility.Collapsed;
        SidebarColumn.Width = new GridLength(visible ? Math.Max(160, settings.SidebarWidth) : 0);
        SidebarSplitterColumn.Width = new GridLength(visible ? 8 : 0);
    }

    private void ApplyDetailsVisibility()
    {
        if (!viewModel.DetailsVisible && DetailsRow.ActualHeight > 50) settings.DetailsHeight = DetailsRow.ActualHeight;
        var visible = viewModel.DetailsVisible;
        DetailsPanel.Visibility = DetailsSplitter.Visibility = visible ? Visibility.Visible : Visibility.Collapsed;
        DetailsRow.Height = new GridLength(visible ? Math.Max(100, settings.DetailsHeight) : 0);
        DetailsSplitterRow.Height = new GridLength(visible ? 8 : 0);
    }

    /// <summary>Nach PC färben: Zeilen tönen, PC-Spalte ausblenden (die Farbe ersetzt sie). Nach Level: PC-Spalte wieder zeigen.</summary>
    private void ApplyColorMode()
    {
        Grid.RowStyle = (Style)FindResource(viewModel.ColorByMachine ? "LogRowByPc" : "LogRow");
        var pcColumn = Grid.Columns.FirstOrDefault(c => ColumnKey(c) == "PC");
        if (pcColumn != null) pcColumn.Visibility = viewModel.ColorByMachine ? Visibility.Collapsed : Visibility.Visible;
    }

    // ───────────── Zeitfilter ─────────────

    private bool syncingCalendar;

    /// <summary>Kalender beim Öffnen auf den vorbelegten Bereich setzen.</summary>
    private void TimePopup_Opened(object? sender, EventArgs e)
    {
        syncingCalendar = true;
        try
        {
            RangeCalendar.SelectedDates.Clear();
            if (viewModel.CustomFromDate is { } from)
            {
                var to = viewModel.CustomToDate ?? from;
                if (to < from) to = from;
                RangeCalendar.SelectedDates.AddRange(from, to);
                RangeCalendar.DisplayDate = to;
            }
            else RangeCalendar.DisplayDate = DateTime.Today;
        }
        finally { syncingCalendar = false; }
    }

    /// <summary>Ein Tag = genau dieser Tag; ein gezogener Bereich = von erstem bis letztem Tag.</summary>
    private void RangeCalendar_SelectedDatesChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (syncingCalendar || RangeCalendar.SelectedDates.Count == 0) return;
        var days = RangeCalendar.SelectedDates;
        var first = days.Min();
        var last = days.Max();
        viewModel.CustomFromDate = first;
        viewModel.CustomToDate = last;
        // Ohne Uhrzeit gilt der ganze Tag; eine Bis-Uhrzeit vom vorherigen Bereich würde sonst überraschen.
        if (string.IsNullOrWhiteSpace(viewModel.CustomFromTime)) viewModel.CustomFromTime = "00:00";
        // Klick im Kalender soll die Maus nicht „festhalten“ (bekanntes WPF-Verhalten).
        Mouse.Capture(null);
    }

    private void RangeFromHere_Click(object sender, RoutedEventArgs e)
    {
        if ((contextEntry ?? viewModel.SelectedEntry) is { } entry) viewModel.SetRangeBoundary(entry, isStart: true);
    }

    private void RangeToHere_Click(object sender, RoutedEventArgs e)
    {
        if ((contextEntry ?? viewModel.SelectedEntry) is { } entry) viewModel.SetRangeBoundary(entry, isStart: false);
    }

    private void UpdateEmptyHint() =>
        EmptyHint.Visibility = viewModel.FolderPath != null && viewModel.Entries.Count == 0 && !viewModel.IsBusy ? Visibility.Visible : Visibility.Collapsed;

    protected override void OnClosing(CancelEventArgs e)
    {
        SaveState();
        if (!AllowClose)
        {
            // Schließen = in den Tray; Beenden geht über das Tray-Menü.
            e.Cancel = true;
            Hide();
        }
        base.OnClosing(e);
    }

    private void Window_PreviewMouseWheel(object sender, MouseWheelEventArgs e)
    {
        if (Keyboard.Modifiers != ModifierKeys.Control) return;
        viewModel.FontSize += e.Delta > 0 ? 1 : -1;
        e.Handled = true;
    }

    private void Window_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.F && Keyboard.Modifiers == ModifierKeys.Control)
        {
            SearchBox.Focus();
            SearchBox.SelectAll();
            e.Handled = true;
        }
        else if (e.Key == Key.F && Keyboard.Modifiers == (ModifierKeys.Control | ModifierKeys.Shift))
        {
            viewModel.SearchAllLogs = true;
            SearchBox.Focus();
            SearchBox.SelectAll();
            e.Handled = true;
        }
        else if (e.Key == Key.C && Keyboard.Modifiers == (ModifierKeys.Control | ModifierKeys.Shift) && Grid.IsKeyboardFocusWithin)
        {
            CopyTable_Click(this, e);
            e.Handled = true;
        }
    }

    private void OnEntriesAppended()
    {
        if (!viewModel.AutoScroll || viewModel.Entries.Count == 0) return;
        Grid.ScrollIntoView(viewModel.Entries[^1]);
    }

    private void RecentButton_Click(object sender, RoutedEventArgs e)
    {
        var menu = new ContextMenu { PlacementTarget = RecentButton, Placement = PlacementMode.Bottom };
        if (settings.RecentFolders.Count == 0) menu.Items.Add(new MenuItem { Header = "Noch keine Ordner geöffnet", IsEnabled = false });
        foreach (var folder in settings.RecentFolders)
        {
            var item = new MenuItem { Header = folder };
            item.Click += (_, _) => viewModel.OpenFolder(folder, null);
            menu.Items.Add(item);
        }
        menu.IsOpen = true;
    }

    // ───────────── Spalten ─────────────

    /// <summary>Titel der Spalte (Einstellungen, Spaltenmenü, TSV-Überschrift).</summary>
    private static string ColumnKey(DataGridColumn column) => column.Header switch
    {
        Views.ColumnHeaderInfo info => info.Title,
        string text => text,
        _ => "",
    };

    /// <summary>Feste Spalten aus dem XAML bekommen ein Kopf-Objekt mit Filterzustand.</summary>
    private void WrapColumnHeaders()
    {
        foreach (var column in Grid.Columns)
            if (column.Header is string title) column.Header = new Views.ColumnHeaderInfo(title, title);
    }

    private void RebuildPropertyColumns()
    {
        foreach (var old in Grid.Columns.Where(c => c.SortMemberPath?.StartsWith(PropertyTagPrefix, StringComparison.Ordinal) == true).ToList())
        {
            RememberColumn(old);
            Grid.Columns.Remove(old);
        }
        var messageIndex = Grid.Columns.IndexOf(Grid.Columns.First(c => ColumnKey(c) == "Nachricht"));
        foreach (var name in viewModel.PropertyColumns)
        {
            var column = new DataGridTextColumn
            {
                Header = new Views.ColumnHeaderInfo(name, LogColumns.ForProperty(name)),
                SortMemberPath = PropertyTagPrefix + name,
                Width = 110,
                Binding = new Binding($"[{name}]") { Mode = BindingMode.OneTime },
                ElementStyle = (Style)FindResource("CellText"),
            };
            Grid.Columns.Insert(messageIndex++, column);
            ApplyColumnSetting(column);
        }
        UpdateColumnFilterMarks();
    }

    private void ApplyColumnSettings()
    {
        foreach (var column in Grid.Columns.ToList()) ApplyColumnSetting(column);
    }

    private void ApplyColumnSetting(DataGridColumn column)
    {
        if (!settings.Columns.TryGetValue(ColumnKey(column), out var setting)) return;
        column.Visibility = setting.Visible ? Visibility.Visible : Visibility.Collapsed;
        if (setting.Width > 20 && !column.Width.IsStar) column.Width = setting.Width;
        if (setting.DisplayIndex >= 0 && setting.DisplayIndex < Grid.Columns.Count)
        {
            try { column.DisplayIndex = setting.DisplayIndex; }
            catch (ArgumentOutOfRangeException) { }
        }
    }

    private void RememberColumn(DataGridColumn column) => settings.Columns[ColumnKey(column)] = new ColumnSetting
    {
        Visible = column.Visibility == Visibility.Visible,
        Width = column.Width.IsStar ? 0 : column.ActualWidth,
        DisplayIndex = column.DisplayIndex,
    };

    private void SaveColumnSettings()
    {
        foreach (var column in Grid.Columns) RememberColumn(column);
    }

    /// <summary>Spalten-Button in der Kopfzeile: Menü mit allen Spalten zum Ein-/Ausblenden.</summary>
    private void ColumnsButton_Click(object sender, RoutedEventArgs e)
    {
        var menu = new ContextMenu { PlacementTarget = ColumnsButton, Placement = PlacementMode.Bottom };
        menu.Items.Add(new MenuItem { Header = "Spalten anzeigen", IsEnabled = false, FontWeight = FontWeights.SemiBold });
        foreach (var column in Grid.Columns.OrderBy(c => c.DisplayIndex))
        {
            var item = new MenuItem { Header = ColumnKey(column), IsCheckable = true, IsChecked = column.Visibility == Visibility.Visible, StaysOpenOnClick = true };
            if (ColumnKey(column) == LogColumns.Message) item.IsEnabled = false;
            item.Click += (_, _) => column.Visibility = item.IsChecked ? Visibility.Visible : Visibility.Collapsed;
            menu.Items.Add(item);
        }
        menu.IsOpen = true;
    }

    // ───────────── Spaltenfilter ─────────────

    /// <summary>Trichter in den Spaltenköpfen: aktiv markieren, filterbar setzen.</summary>
    private void UpdateColumnFilterMarks()
    {
        var active = viewModel.ColumnFilters.Select(f => f.Column).ToHashSet();
        foreach (var column in Grid.Columns)
        {
            var key = FilterKey(column);
            if (column.Header is not Views.ColumnHeaderInfo info) continue;
            info.IsFilterable = key != LogColumns.Level;
            info.IsActive = active.Contains(key) || (key == LogColumns.Time && viewModel.HasTimeFilter);
        }
    }

    private void Grid_HeaderButtonClick(object sender, RoutedEventArgs e)
    {
        if (e.OriginalSource is not Button { Tag: "ColumnFilter" } button || button.TemplatedParent is not DataGridColumnHeader { Column: { } column } header) return;
        e.Handled = true;
        OpenColumnFilter(FilterKey(column), header);
    }

    private void OpenColumnFilter(string key, FrameworkElement anchor)
    {
        if (key == LogColumns.Time) { viewModel.IsTimePopupOpen = true; return; }
        if (key == LogColumns.Level) return;
        ColumnFilterPopup.PlacementTarget = anchor;
        _ = viewModel.OpenColumnFilterAsync(key);
    }

    private void ColumnFilterPopup_Opened(object? sender, EventArgs e) =>
        Dispatcher.BeginInvoke(() => { ColumnFilterSearch.Focus(); Keyboard.Focus(ColumnFilterSearch); }, System.Windows.Threading.DispatcherPriority.Input);

    private void FilterChip_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is ColumnFilter filter) OpenColumnFilter(filter.Column, (FrameworkElement)sender);
    }

    // ───────────── Kopieren ─────────────

    private List<LogEntry> SelectedEntries()
    {
        // In Tabellenreihenfolge, nicht in Klickreihenfolge.
        var selected = Grid.SelectedItems.OfType<LogEntry>().ToHashSet();
        if (selected.Count <= 1) return selected.ToList();
        return viewModel.Entries.Where(selected.Contains).ToList();
    }

    private void CopyRaw_Executed(object sender, ExecutedRoutedEventArgs e) => CopyRaw_Click(sender, e);

    private void CopyRaw_Click(object sender, RoutedEventArgs e) =>
        Copied(ClipboardHelper.SetText(string.Join(Environment.NewLine, SelectedEntries().Select(entry => entry.RawText.Replace("\n", Environment.NewLine)))));

    private void CopyMessage_Click(object sender, RoutedEventArgs e) =>
        Copied(ClipboardHelper.SetText(string.Join(Environment.NewLine, SelectedEntries().Select(entry => entry.Message.Replace("\n", Environment.NewLine)))));

    /// <summary>Sichtbare Spalten als Tab-getrennter Text mit Überschrift – lässt sich direkt in Excel einfügen.</summary>
    private void CopyTable_Click(object sender, RoutedEventArgs e)
    {
        var columns = Grid.Columns.Where(c => c.Visibility == Visibility.Visible).OrderBy(c => c.DisplayIndex).ToList();
        var text = new StringBuilder();
        text.AppendLine(string.Join("\t", columns.Select(ColumnKey)));
        foreach (var entry in SelectedEntries())
            text.AppendLine(string.Join("\t", columns.Select(c => Clean(CellValue(c, entry)))));
        Copied(ClipboardHelper.SetText(text.ToString()));

        static string Clean(string? value) => (value ?? "").Replace('\t', ' ').Replace("\r", "").Replace('\n', ' ');
    }

    private void CopyCell_Click(object sender, RoutedEventArgs e)
    {
        if (contextColumn != null && contextEntry != null) Copied(ClipboardHelper.SetText(CellValue(contextColumn, contextEntry)));
    }

    /// <summary>Spaltenschlüssel für Filter/Kopieren: Überschrift, bei Zusatzspalten „prop:Name“.</summary>
    private static string FilterKey(DataGridColumn column) => (column.Header as Views.ColumnHeaderInfo)?.Key ?? ColumnKey(column);

    private static string? CellValue(DataGridColumn column, LogEntry entry) => LogColumns.Getter(FilterKey(column))?.Invoke(entry);

    private void Grid_PreviewMouseRightButtonDown(object sender, MouseButtonEventArgs e)
    {
        contextColumn = null;
        contextEntry = null;
        var element = e.OriginalSource as DependencyObject;
        while (element != null && element is not DataGridCell) element = VisualTreeHelper.GetParent(element);
        if (element is not DataGridCell cell) return;
        contextColumn = cell.Column;
        contextEntry = cell.DataContext as LogEntry;
        // Rechtsklick auf eine nicht markierte Zeile markiert nur diese (wie im Explorer).
        if (contextEntry != null && !Grid.SelectedItems.Contains(contextEntry)) Grid.SelectedItem = contextEntry;
    }

    private void CopyDetailField_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is DetailField field) Copied(ClipboardHelper.SetText(field.Value));
    }

    private void CopyDetailValue_Executed(object sender, ExecutedRoutedEventArgs e)
    {
        // Markierter Text in einem Wertfeld wird von der TextBox selbst kopiert; sonst der ganze Wert der Zeile.
        if (DetailList.SelectedItem is DetailField field) Copied(ClipboardHelper.SetText(field.Value));
    }

    private void CopyAllDetails_Click(object sender, RoutedEventArgs e)
    {
        var entry = viewModel.SelectedEntry;
        if (entry == null) return;
        var text = new StringBuilder();
        foreach (var field in viewModel.DetailFields) text.AppendLine($"{field.Name}: {field.Value}");
        if (!string.IsNullOrEmpty(entry.Exception)) text.AppendLine().AppendLine(entry.Exception.Replace("\n", Environment.NewLine));
        Copied(ClipboardHelper.SetText(text.ToString()));
    }

    private void CopyHits_Executed(object sender, ExecutedRoutedEventArgs e)
    {
        var hits = HitList.SelectedItems.OfType<SearchHit>().OrderBy(h => viewModel.SearchHits.IndexOf(h));
        Copied(ClipboardHelper.SetText(string.Join(Environment.NewLine, hits.Select(h => $"{h.Machine}\t{h.FileName}\t{h.LineNumber}\t{h.Text}"))));
    }

    private void Copied(bool ok) { if (!ok) MessageBox.Show(this, "Die Zwischenablage ist gerade belegt. Bitte erneut versuchen.", "LogViewer", MessageBoxButton.OK, MessageBoxImage.Information); }

    // ───────────── Suchergebnisse ─────────────

    private async void HitList_MouseDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if ((e.OriginalSource as FrameworkElement)?.DataContext is SearchHit hit) await JumpAsync(hit);
    }

    private async void HitList_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter && HitList.SelectedItem is SearchHit hit)
        {
            e.Handled = true;
            await JumpAsync(hit);
        }
    }

    private async System.Threading.Tasks.Task JumpAsync(SearchHit hit)
    {
        await viewModel.JumpToHitAsync(hit);
        if (viewModel.SelectedEntry != null)
        {
            Grid.UpdateLayout();
            Grid.ScrollIntoView(viewModel.SelectedEntry);
            viewModel.SelectedDetailTab = 0;
        }
    }
}
