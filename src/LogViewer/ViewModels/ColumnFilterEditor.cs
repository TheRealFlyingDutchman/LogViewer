using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Windows.Input;
using LogViewer.Infrastructure;
using LogViewer.Services;

namespace LogViewer.ViewModels;

/// <summary>Inhalt des Spaltenfilter-Popups: Werteliste zum Anhaken, Suche, optional „enthält“-Textfilter.</summary>
public sealed class ColumnFilterEditor : ObservableObject
{
    /// <summary>Mehr Werte (z. B. Barcodes) machen die Liste unbrauchbar; dafür gibt es den Textfilter.</summary>
    public const int MaxValues = 3_000;

    private readonly List<FilterValueItem> all;
    private string searchText = "";
    private bool useContains;
    private bool updatingAll;

    public ColumnFilterEditor(string column, IReadOnlyList<(string Value, int Count)> values, ColumnFilter? existing,
        Action<ColumnFilter?> apply, Action cancel)
    {
        Column = column;
        IsTruncated = values.Count > MaxValues;
        TotalValues = values.Count;
        var shown = IsTruncated ? values.OrderByDescending(v => v.Count).Take(MaxValues) : values;
        all = shown.OrderBy(v => v.Value, NaturalComparer.Instance)
            .Select(v => new FilterValueItem(v.Value, v.Count, IsInitiallyChecked(existing, v.Value), OnItemChanged)).ToList();
        if (existing?.Mode == ColumnFilterMode.Contains)
        {
            searchText = existing.Text ?? "";
            useContains = true;
        }
        Items = new ObservableCollection<FilterValueItem>(Visible());
        ApplyCommand = new RelayCommand(() => apply(Build()));
        ClearCommand = new RelayCommand(() => apply(null));
        CancelCommand = new RelayCommand(cancel);
    }

    public string Column { get; }
    public string Title => "Filter: " + LogColumns.Label(Column);
    public bool IsTruncated { get; }
    public int TotalValues { get; }
    public string TruncatedHint => $"{TotalValues:N0} verschiedene Werte – die {MaxValues:N0} häufigsten sind gelistet. Für andere die Suche als Textfilter verwenden.";
    public ObservableCollection<FilterValueItem> Items { get; }
    public bool HasNoItems => Items.Count == 0;

    public ICommand ApplyCommand { get; }
    public ICommand ClearCommand { get; }
    public ICommand CancelCommand { get; }

    public string SearchText
    {
        get => searchText;
        set
        {
            if (!SetField(ref searchText, value)) return;
            Items.Clear();
            foreach (var item in Visible()) Items.Add(item);
            if (value.Trim().Length == 0) UseContains = false;
            OnPropertyChanged(nameof(AllChecked));
            OnPropertyChanged(nameof(HasSearch));
            OnPropertyChanged(nameof(ContainsLabel));
            OnPropertyChanged(nameof(HasNoItems));
        }
    }

    public bool HasSearch => searchText.Trim().Length > 0;
    public string ContainsLabel => $"Als Textfilter: enthält „{searchText.Trim()}“";

    /// <summary>Statt der angehakten Werte alle Einträge zeigen, deren Wert den Suchtext enthält.</summary>
    public bool UseContains { get => useContains; set => SetField(ref useContains, value); }

    /// <summary>Alle sichtbaren Werte an/aus; null = teilweise.</summary>
    public bool? AllChecked
    {
        get
        {
            if (Items.Count == 0) return false;
            var checkedCount = Items.Count(i => i.IsChecked);
            return checkedCount == 0 ? false : checkedCount == Items.Count ? true : null;
        }
        set
        {
            var check = value ?? true;
            updatingAll = true;
            foreach (var item in Items) item.IsChecked = check;
            updatingAll = false;
            OnPropertyChanged();
        }
    }

    private IEnumerable<FilterValueItem> Visible()
    {
        var text = searchText.Trim();
        return text.Length == 0 ? all : all.Where(i => i.Value.Contains(text, StringComparison.OrdinalIgnoreCase));
    }

    private void OnItemChanged()
    {
        if (!updatingAll) OnPropertyChanged(nameof(AllChecked));
    }

    private static bool IsInitiallyChecked(ColumnFilter? existing, string value) => existing?.Mode switch
    {
        ColumnFilterMode.Include => existing.Values.Contains(value),
        ColumnFilterMode.Exclude => !existing.Values.Contains(value),
        _ => true,
    };

    /// <summary>
    /// Ergebnis: null = kein Filter. Sind weniger Werte abgehakt als angehakt, wird „ohne …“ gespeichert –
    /// dann bleiben neue Werte (live) sichtbar; sonst „nur …“.
    /// </summary>
    public ColumnFilter? Build()
    {
        var text = searchText.Trim();
        if (UseContains && text.Length > 0) return ColumnFilter.Contains(Column, text);
        var unchecked_ = all.Where(i => !i.IsChecked).Select(i => i.Value).ToList();
        if (unchecked_.Count == 0) return null;
        var checked_ = all.Where(i => i.IsChecked).Select(i => i.Value).ToList();
        return unchecked_.Count <= checked_.Count
            ? ColumnFilter.Exclude(Column, unchecked_)
            : ColumnFilter.Include(Column, checked_);
    }
}

/// <summary>Ein Wert in der Liste mit Anzahl der Einträge.</summary>
public sealed class FilterValueItem : ObservableObject
{
    private bool isChecked;
    private readonly Action changed;

    public FilterValueItem(string value, int count, bool isChecked, Action changed)
    {
        Value = value;
        Count = count;
        this.isChecked = isChecked;
        this.changed = changed;
    }

    public string Value { get; }
    public string Display => Value.Length == 0 ? "(leer)" : Value;
    public bool IsEmpty => Value.Length == 0;
    public int Count { get; }
    public bool IsChecked { get => isChecked; set { if (SetField(ref isChecked, value)) changed(); } }
}
