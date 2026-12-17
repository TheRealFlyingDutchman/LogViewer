using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using LogViewer.ViewModels;

namespace LogViewer.Views;

/// <summary>Zeitfilter-Popup. Code-Behind nur für den Kalender (SelectedDates ist nicht bindbar).</summary>
public partial class TimeFilterPanel : UserControl
{
    private bool syncing;

    public TimeFilterPanel() => InitializeComponent();

    private TimeFilterViewModel? Model => DataContext as TimeFilterViewModel;

    /// <summary>Beim Öffnen den Kalender auf den vorbelegten Bereich setzen.</summary>
    private void Panel_IsVisibleChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (!IsVisible || Model is not { } model) return;
        syncing = true;
        try
        {
            RangeCalendar.SelectedDates.Clear();
            if (model.FromDate is { } from)
            {
                var to = model.ToDate is { } end && end >= from ? end : from;
                RangeCalendar.SelectedDates.AddRange(from, to);
                RangeCalendar.DisplayDate = to;
            }
            else RangeCalendar.DisplayDate = DateTime.Today;
        }
        finally { syncing = false; }
    }

    /// <summary>Ein Tag = genau dieser Tag; ein gezogener Bereich = von erstem bis letztem Tag.</summary>
    private void RangeCalendar_SelectedDatesChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (syncing || Model is not { } model || RangeCalendar.SelectedDates.Count == 0) return;
        model.FromDate = RangeCalendar.SelectedDates.Min();
        model.ToDate = RangeCalendar.SelectedDates.Max();
        if (string.IsNullOrWhiteSpace(model.FromTime)) model.FromTime = "00:00";
        // Klick im Kalender soll die Maus nicht „festhalten“ (bekanntes WPF-Verhalten).
        Mouse.Capture(null);
    }
}
