using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;

namespace LogViewer.Infrastructure;

/// <summary>Holt ein Fenster zuverlässig in den Vordergrund (auch wenn es aus dem Tray kommt). Vorlage: GitProjectMonitor.</summary>
internal static class Foreground
{
    public static void BringToFront(Window window)
    {
        window.Show();
        if (window.WindowState == WindowState.Minimized) window.WindowState = WindowState.Normal;
        window.Activate();
        window.Topmost = true; window.Topmost = false;
        window.Focus();
        Force(new WindowInteropHelper(window).Handle);
    }

    private static void Force(IntPtr window)
    {
        if (window == IntPtr.Zero || GetForegroundWindow() == window) return;
        var foregroundThread = GetWindowThreadProcessId(GetForegroundWindow(), IntPtr.Zero);
        var ownThread = GetCurrentThreadId();
        var attached = foregroundThread != 0 && foregroundThread != ownThread && AttachThreadInput(ownThread, foregroundThread, true);
        try { BringWindowToTop(window); SetForegroundWindow(window); }
        finally { if (attached) AttachThreadInput(ownThread, foregroundThread, false); }
    }

    [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr window, IntPtr processId);
    [DllImport("kernel32.dll")] private static extern uint GetCurrentThreadId();
    [DllImport("user32.dll")] private static extern bool AttachThreadInput(uint attach, uint attachTo, bool doAttach);
    [DllImport("user32.dll")] private static extern bool BringWindowToTop(IntPtr window);
    [DllImport("user32.dll")] private static extern bool SetForegroundWindow(IntPtr window);
}
