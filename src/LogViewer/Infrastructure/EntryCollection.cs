using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;
using LogViewer.Models;

namespace LogViewer.Infrastructure;

/// <summary>
/// ObservableCollection, die große Mengen mit einem einzigen Reset austauscht (statt 100.000 Add-Events)
/// und für Live-Nachschub einzelne Adds meldet, damit Auswahl und Scrollposition erhalten bleiben.
/// </summary>
public sealed class EntryCollection : ObservableCollection<LogEntry>
{
    private const int MaxSingleAdds = 500;

    public void ReplaceAll(IReadOnlyList<LogEntry> entries)
    {
        CheckReentrancy();
        var list = (List<LogEntry>)Items;
        list.Clear();
        list.AddRange(entries);
        RaiseReset();
    }

    public void Append(IReadOnlyList<LogEntry> entries)
    {
        if (entries.Count == 0) return;
        if (entries.Count > MaxSingleAdds)
        {
            CheckReentrancy();
            ((List<LogEntry>)Items).AddRange(entries);
            RaiseReset();
            return;
        }
        foreach (var entry in entries) Add(entry);
    }

    private void RaiseReset()
    {
        OnPropertyChanged(new PropertyChangedEventArgs(nameof(Count)));
        OnPropertyChanged(new PropertyChangedEventArgs("Item[]"));
        OnCollectionChanged(new NotifyCollectionChangedEventArgs(NotifyCollectionChangedAction.Reset));
    }
}
