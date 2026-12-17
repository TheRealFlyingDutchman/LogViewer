using System.Runtime.InteropServices;
using System.Threading;
using System.Windows;

namespace LogViewer.Infrastructure;

/// <summary>Zwischenablage mit Wiederholung – sie ist manchmal kurz von anderen Programmen gesperrt.</summary>
public static class ClipboardHelper
{
    public static bool SetText(string? text)
    {
        if (string.IsNullOrEmpty(text)) return false;
        for (var attempt = 0; attempt < 5; attempt++)
        {
            try { Clipboard.SetDataObject(text, true); return true; }
            catch (COMException) { Thread.Sleep(30); }
        }
        return false;
    }
}
