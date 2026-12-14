using System.Runtime.InteropServices;
using AIQuotaBar.App.Layout;

namespace AIQuotaBar.App.Platform;

internal static class GhostMode
{
    internal static bool Allowed(bool requested, bool pro, WidgetDockMode mode, bool settingsOpen) =>
        requested && pro && mode == WidgetDockMode.Floating && !settingsOpen;

    // Window styles are 32-bit values on both x86 and x64.
    internal static bool Apply(IntPtr hwnd, bool enabled)
    {
        if (hwnd == IntPtr.Zero) return false;
        const int extendedStyle = -20, transparent = 0x20;
        int previous = GetWindowLong(hwnd, extendedStyle);
        int next = enabled ? previous | transparent : previous & ~transparent;
        if (previous != next) SetWindowLong(hwnd, extendedStyle, next);
        return (GetWindowLong(hwnd, extendedStyle) & transparent) != 0;
    }

    [DllImport("user32.dll", EntryPoint = "GetWindowLongW")] private static extern int GetWindowLong(IntPtr hwnd, int index);
    [DllImport("user32.dll", EntryPoint = "SetWindowLongW")] private static extern int SetWindowLong(IntPtr hwnd, int index, int style);
}
