using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows.Input;
using LogViewer.Infrastructure;
using LogViewer.Services;

namespace LogViewer.ViewModels;

/// <summary>Zeitfilter: aktiver Zeitraum plus Popup mit Schnellauswahl und eigenem Bereich (Datum + Uhrzeit).</summary>
public sealed class TimeFilterViewModel : ObservableObject
{
    /// <summary>Erster und letzter Zeitstempel der geladenen Daten (für Vorbelegung und Hinweis).</summary>
    private readonly Func<(DateTime First, DateTime Last)?> dataRange;
    private TimeRange selected = TimeRange.All;
    private bool isPopupOpen;
    private DateTime? fromDate;
    private string fromTime = "00:00";
    private DateTime? toDate;
    private string toTime = "";
    private string? error;

    public TimeFilterViewModel(Func<(DateTime First, DateTime Last)?> dataRange)
    {
        this.dataRange = dataRange;
        SelectPresetCommand = new RelayCommand(p => { if (p is TimeRange range) Select(range); });
        ApplyCustomCommand = new RelayCommand(ApplyCustom);
        ClearCommand = new RelayCommand(() => Select(TimeRange.All));
        FromNowCommand = new RelayCommand(() => { FromDate = DateTime.Today; FromTime = DateTime.Now.ToString("HH:mm"); });
        ToNowCommand = new RelayCommand(() => { ToDate = DateTime.Today; ToTime = DateTime.Now.ToString("HH:mm"); });
        ToOpenCommand = new RelayCommand(() => { ToDate = null; ToTime = ""; });
    }

    /// <summary>Der Zeitraum hat sich geändert → neu filtern.</summary>
    public event Action? Changed;

    public IReadOnlyList<TimeRange> Presets => TimeRange.Presets;

    public TimeRange Selected
    {
        get => selected;
        set
        {
            if (!SetField(ref selected, value)) return;
            OnPropertyChanged(nameof(HasFilter));
            Changed?.Invoke();
        }
    }

    public bool HasFilter => !Selected.IsAll;

    /// <summary>Zurück auf „Alles“, ohne <see cref="Changed"/> auszulösen (der Aufrufer filtert selbst).</summary>
    public void ResetSilently()
    {
        selected = TimeRange.All;
        OnPropertyChanged(nameof(Selected));
        OnPropertyChanged(nameof(HasFilter));
    }

    public bool IsPopupOpen
    {
        get => isPopupOpen;
        set { if (SetField(ref isPopupOpen, value) && value) Prefill(); }
    }

    public DateTime? FromDate { get => fromDate; set { if (SetField(ref fromDate, value)) Error = null; } }
    public string FromTime { get => fromTime; set { if (SetField(ref fromTime, value)) Error = null; } }
    public DateTime? ToDate { get => toDate; set { if (SetField(ref toDate, value)) Error = null; } }
    public string ToTime { get => toTime; set { if (SetField(ref toTime, value)) Error = null; } }
    public string? Error { get => error; private set => SetField(ref error, value); }

    public string DataRangeText => dataRange() is { } range ? "Geladene Daten: " + TimeRange.Describe(range.First, range.Last) : "Keine Daten geladen";

    public ICommand SelectPresetCommand { get; }
    public ICommand ApplyCustomCommand { get; }
    public ICommand ClearCommand { get; }
    public ICommand FromNowCommand { get; }
    public ICommand ToNowCommand { get; }
    public ICommand ToOpenCommand { get; }

    private void Select(TimeRange range)
    {
        Selected = range;
        IsPopupOpen = false;
    }

    /// <summary>Popup vorbelegen: aktueller Filter, sonst ab Beginn der geladenen Daten (auf die Minute abgerundet).</summary>
    private void Prefill()
    {
        var (from, to) = Selected.Resolve(DateTime.Now);
        if (from == null && to == null && dataRange() is { } range)
            from = range.First.AddTicks(-(range.First.Ticks % TimeSpan.TicksPerMinute));
        from ??= DateTime.Today;
        FromDate = from.Value.Date;
        FromTime = TimeRange.FormatTime(from.Value, isEnd: false);
        ToDate = to?.Date;
        // Ende des Tages (z. B. „Gestern“) als leeres Feld = „ganzer Tag“.
        ToTime = to == null || to.Value.TimeOfDay >= TimeSpan.FromDays(1) - TimeSpan.FromTicks(1) ? "" : TimeRange.FormatTime(to.Value, isEnd: true);
        Error = null;
        OnPropertyChanged(nameof(DataRangeText));
    }

    private void ApplyCustom()
    {
        DateTime? from = null, to = null;
        if (FromDate is { } date)
        {
            if (!TimeRange.TryParseTime(string.IsNullOrWhiteSpace(FromTime) ? "0:00" : FromTime, out var time)) { Error = "Von-Uhrzeit nicht lesbar (z. B. 08:30 oder 8:30:15)."; return; }
            from = date.Date + time;
        }
        if (ToDate != null || !string.IsNullOrWhiteSpace(ToTime))
        {
            var day = (ToDate ?? FromDate ?? DateTime.Today).Date;
            if (string.IsNullOrWhiteSpace(ToTime)) to = day.AddDays(1).AddTicks(-1);
            else if (TimeRange.TryParseTime(ToTime, out var time))
                // „bis 12:30“ schließt die ganze Minute 12:30 ein, „bis 12:30:15“ die ganze Sekunde.
                to = day + time + (ToTime.Count(c => c == ':') >= 2 ? TimeSpan.FromSeconds(1) : TimeSpan.FromMinutes(1)) - TimeSpan.FromTicks(1);
            else { Error = "Bis-Uhrzeit nicht lesbar (z. B. 12:30)."; return; }
        }
        if (from > to) { Error = "„Von“ liegt nach „Bis“."; return; }
        Select(from == null && to == null ? TimeRange.All : TimeRange.Custom(from, to));
    }

    /// <summary>Rechtsklick „Ab hier“ / „Bis hier“: eine Grenze auf den Zeitpunkt eines Eintrags setzen.</summary>
    public void SetBoundary(DateTime timestamp, bool isStart)
    {
        if (timestamp == DateTime.MinValue) return;
        var (from, to) = Selected.Resolve(DateTime.Now);
        if (isStart) { from = timestamp; if (to < from) to = null; }
        else { to = timestamp; if (from > to) from = null; }
        Selected = TimeRange.Custom(from, to);
    }
}
