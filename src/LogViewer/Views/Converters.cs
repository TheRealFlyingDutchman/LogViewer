using System;
using System.Globalization;
using System.Windows;
using System.Windows.Data;
using System.Windows.Media;
using LogViewer.Models;
using LogViewer.ViewModels;

namespace LogViewer.Views;

/// <summary>LogLevel → Kürzel ("label"), Textfarbe ("fg") oder Badge-Hintergrund ("soft").</summary>
public sealed class LevelConverter : IValueConverter
{
    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        if (value is not LogLevel level) return null;
        var name = level switch
        {
            LogLevel.Trace => "Trace", LogLevel.Debug => "Debug", LogLevel.Information => "Info",
            LogLevel.Warning => "Warning", LogLevel.Error => "Error", LogLevel.Critical => "Critical", _ => "Unknown",
        };
        return (parameter as string) switch
        {
            "fg" => Application.Current.TryFindResource(name + "Brush"),
            "soft" => Application.Current.TryFindResource(name + "SoftBrush") ?? Brushes.Transparent,
            _ => Label(level),
        };
    }

    public static string Label(LogLevel level) => level switch
    {
        LogLevel.Trace => "TRC", LogLevel.Debug => "DBG", LogLevel.Information => "INF", LogLevel.Warning => "WRN",
        LogLevel.Error => "ERR", LogLevel.Critical => "FTL", _ => "???",
    };

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) => throw new NotSupportedException();
}

/// <summary>PC-Name → Farbe; Parameter "soft" liefert die helle Zeilentönung.</summary>
public sealed class MachineBrushConverter : IValueConverter
{
    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture) => value is not string machine ? null
        : parameter as string == "soft" ? MachineColors.GetSoft(machine) : MachineColors.Get(machine);
    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) => throw new NotSupportedException();
}

/// <summary>null/leer/false/0 → Collapsed, sonst Visible. Parameter "invert" kehrt um.</summary>
public sealed class VisibilityConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        var visible = value switch
        {
            null => false,
            bool b => b,
            string s => s.Length > 0,
            int i => i != 0,
            System.Collections.ICollection c => c.Count > 0,
            _ => true,
        };
        if (parameter as string == "invert") visible = !visible;
        return visible ? Visibility.Visible : Visibility.Collapsed;
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) => throw new NotSupportedException();
}

/// <summary>Zeitstempel kompakt mit Datum (Logs über mehrere Tage); MinValue (Text vor dem ersten Eintrag) leer.</summary>
public sealed class TimestampConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) => value is DateTime time
        ? time == DateTime.MinValue ? "" : time.ToString("dd.MM. HH:mm:ss.fff", CultureInfo.InvariantCulture)
        : "";

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) => throw new NotSupportedException();
}

/// <summary>bool umkehren (z. B. für das zweite Segment eines Umschalters).</summary>
public sealed class InvertBoolConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) => value is not true;
    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) => value is not true;
}

/// <summary>true, wenn beide Werte dasselbe Objekt sind (z. B. „diese Schnellauswahl ist aktiv“).</summary>
public sealed class SameObjectConverter : IMultiValueConverter
{
    public object Convert(object?[] values, Type targetType, object? parameter, CultureInfo culture) => values.Length == 2 && ReferenceEquals(values[0], values[1]);
    public object[] ConvertBack(object? value, Type[] targetTypes, object? parameter, CultureInfo culture) => throw new NotSupportedException();
}
