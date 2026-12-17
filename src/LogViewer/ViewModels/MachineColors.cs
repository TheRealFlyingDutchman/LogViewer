using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows.Media;

namespace LogViewer.ViewModels;

/// <summary>
/// Farbe je PC. Die PCs des geöffneten Ordners bekommen der Reihe nach unterschiedliche Farben (keine Dopplungen bis 12 PCs);
/// unbekannte PCs fallen auf einen stabilen Hash zurück. Kein Rot/Orange/Gelb – das ist für Warnungen und Fehler reserviert.
/// </summary>
public static class MachineColors
{
    private static readonly string[] Colors =
    {
        "#2563EB", "#16A34A", "#9333EA", "#0891B2", "#DB2777", "#4F46E5",
        "#0D9488", "#65A30D", "#0284C7", "#7C3AED", "#059669", "#C026D3",
    };

    private static readonly SolidColorBrush[] Strong = Colors.Select(c => Freeze((Color)ColorConverter.ConvertFromString(c))).ToArray();
    /// <summary>Zeilentönung: Farbe zu 9 % auf Weiß – deutlich unterscheidbar, Text bleibt gut lesbar.</summary>
    private static readonly SolidColorBrush[] Soft = Strong.Select(b => Freeze(Blend(b.Color, 0.09))).ToArray();
    private static Dictionary<string, int> assigned = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Vergibt Farben in sortierter Reihenfolge der PC-Namen.</summary>
    public static void Assign(IEnumerable<string> machines)
    {
        assigned = machines.Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(m => m, StringComparer.OrdinalIgnoreCase)
            .Select((machine, index) => (machine, index))
            .ToDictionary(x => x.machine, x => x.index % Colors.Length, StringComparer.OrdinalIgnoreCase);
    }

    public static SolidColorBrush Get(string machine) => Strong[IndexOf(machine)];
    public static SolidColorBrush GetSoft(string machine) => Soft[IndexOf(machine)];

    private static int IndexOf(string machine)
    {
        if (assigned.TryGetValue(machine, out var index)) return index;
        // FNV-1a: string.GetHashCode ist pro Prozess zufällig, die Farbe soll aber gleich bleiben.
        var hash = 2166136261u;
        foreach (var c in machine.ToUpperInvariant()) hash = (hash ^ c) * 16777619u;
        return (int)(hash % (uint)Colors.Length);
    }

    private static Color Blend(Color color, double amount) => Color.FromRgb(
        (byte)(255 + (color.R - 255) * amount),
        (byte)(255 + (color.G - 255) * amount),
        (byte)(255 + (color.B - 255) * amount));

    private static SolidColorBrush Freeze(Color color)
    {
        var brush = new SolidColorBrush(color);
        brush.Freeze();
        return brush;
    }
}
