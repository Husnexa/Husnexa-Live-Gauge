using System;
using System.Runtime.InteropServices;

namespace HusnexaLiveGauge;

/// <summary>Win32 helpers that place a window inside the Windows taskbar, just left of the clock / tray area.</summary>
internal static class TaskbarHost
{
    [StructLayout(LayoutKind.Sequential)]
    private struct RECT { public int L, T, R, B; }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr FindWindow(string cls, string? title);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr FindWindowEx(IntPtr parent, IntPtr after, string cls, string? title);

    [DllImport("user32.dll")] private static extern bool GetWindowRect(IntPtr h, out RECT r);
    [DllImport("user32.dll", SetLastError = true)] private static extern IntPtr SetParent(IntPtr child, IntPtr newParent);
    [DllImport("user32.dll")] private static extern int GetWindowLong(IntPtr h, int index);
    [DllImport("user32.dll")] private static extern int SetWindowLong(IntPtr h, int index, int value);
    [DllImport("user32.dll")]
    private static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int cx, int cy, uint flags);

    private const int GWL_STYLE = -16;
    private const int WS_CHILD = 0x40000000;
    private const int WS_CLIPSIBLINGS = 0x04000000;
    private const uint SWP_NOACTIVATE = 0x0010, SWP_SHOWWINDOW = 0x0040;
    private static readonly IntPtr HWND_TOP = IntPtr.Zero;
    private static readonly IntPtr HWND_TOPMOST = new(-1);

    /// <summary>Height of the taskbar in device pixels, or 0 if it can't be found.</summary>
    public static int Height()
    {
        var tray = FindWindow("Shell_TrayWnd", null);
        return tray != IntPtr.Zero && GetWindowRect(tray, out var t) ? t.B - t.T : 0;
    }

    [DllImport("user32.dll")] public static extern bool IsWindow(IntPtr h);

    public static bool TaskbarExists() => FindWindow("Shell_TrayWnd", null) != IntPtr.Zero;

    /// <summary>Turns the window into a child of the taskbar so it is drawn inside it. False if that isn't possible.</summary>
    public static bool Embed(IntPtr hwnd)
    {
        try
        {
            var tray = FindWindow("Shell_TrayWnd", null);
            if (tray == IntPtr.Zero) return false;

            int style = GetWindowLong(hwnd, GWL_STYLE);
            style = (style & ~unchecked((int)0x80000000)) | WS_CHILD | WS_CLIPSIBLINGS;   // popup -> child
            int original = GetWindowLong(hwnd, GWL_STYLE);
            SetWindowLong(hwnd, GWL_STYLE, style);
            if (SetParent(hwnd, tray) != IntPtr.Zero) return true;
            SetWindowLong(hwnd, GWL_STYLE, original);
            return false;
        }
        catch { return false; }
    }

    /// <summary>Puts the window (size in device pixels) in the middle of the taskbar's height, left of the tray area.</summary>
    public static void Place(IntPtr hwnd, int width, int height, bool embedded)
    {
        var tray = FindWindow("Shell_TrayWnd", null);
        if (tray == IntPtr.Zero || !GetWindowRect(tray, out var t)) return;

        int rightEdge = t.R;
        var notify = FindWindowEx(tray, IntPtr.Zero, "TrayNotifyWnd", null);
        if (notify != IntPtr.Zero && GetWindowRect(notify, out var n) && n.L > t.L) rightEdge = n.L;

        int x = rightEdge - width - 8;
        int y = t.T + Math.Max(0, (t.B - t.T - height) / 2);

        if (embedded)
            SetWindowPos(hwnd, HWND_TOP, x - t.L, y - t.T, width, height, SWP_NOACTIVATE | SWP_SHOWWINDOW);
        else
            SetWindowPos(hwnd, HWND_TOPMOST, x, y, width, height, SWP_NOACTIVATE | SWP_SHOWWINDOW);
    }
}
