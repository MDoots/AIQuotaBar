using System.Runtime.InteropServices;
using System.Windows.Interop;

namespace AIQuotaBar.App.Platform;

public enum HotkeyPreset { CtrlAltQ, CtrlShiftQ, CtrlAltA, WinAltQ }

internal sealed class GlobalHotkeyManager : IDisposable
{
    private const int Id = 0x4151;
    private readonly Func<uint, uint, bool> _register;
    private readonly Action _unregister;
    private readonly Action _detach;
    private readonly Action _toggle;
    private bool _registered;
    private HotkeyPreset _active;
    private bool _disposed;
    internal string Status { get; private set; } = "Shortcut off.";

    internal GlobalHotkeyManager(HwndSource source, Action toggle)
        : this((mods, key) => RegisterHotKey(source.Handle, Id, mods | 0x4000, key),
            () => UnregisterHotKey(source.Handle, Id), toggle)
    {
        source.AddHook(OnMessage);
        _detach = () => source.RemoveHook(OnMessage);
    }

    internal GlobalHotkeyManager(Func<uint, uint, bool> register, Action unregister, Action toggle)
    {
        _register = register;
        _unregister = unregister;
        _toggle = toggle;
        _detach = () => { };
    }

    internal void Configure(bool enabled, HotkeyPreset preset)
    {
        if (_disposed || (_registered && enabled && _active == preset)) return;
        if (_registered) _unregister();
        _registered = false;
        Status = "Shortcut off.";
        if (!enabled) return;
        var (modifiers, key) = preset switch
        {
            HotkeyPreset.CtrlShiftQ => (6u, 0x51u),
            HotkeyPreset.CtrlAltA => (3u, 0x41u),
            HotkeyPreset.WinAltQ => (9u, 0x51u),
            _ => (3u, 0x51u)
        };
        _registered = _register(modifiers, key);
        _active = preset;
        Status = _registered ? "Shortcut active." : "Shortcut unavailable or already in use. Choose another preset.";
    }

    private IntPtr OnMessage(IntPtr hwnd, int message, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (_registered && message == 0x0312 && wParam.ToInt64() == Id)
        {
            handled = true;
            _toggle();
        }
        return IntPtr.Zero;
    }

    public void Dispose()
    {
        if (_disposed) return;
        if (_registered) _unregister();
        _registered = false;
        _disposed = true;
        _detach();
    }

    [DllImport("user32.dll")] private static extern bool RegisterHotKey(IntPtr hwnd, int id, uint modifiers, uint key);
    [DllImport("user32.dll")] private static extern bool UnregisterHotKey(IntPtr hwnd, int id);
}
