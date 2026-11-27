using System.Windows.Interop;

namespace Charon.App.Services;

public sealed class GlobalHotkeyService : IDisposable
{
    private const int HotkeyId = 0x4348; // "CH"
    private HwndSource? _source;
    private IntPtr _hwnd;
    private bool _isRegistered;

    public event EventHandler? HotkeyPressed;

    public (bool Success, string? ErrorMessage) Register(IntPtr hwnd, uint modifiers, uint virtualKey)
    {
        Unregister();

        _hwnd = hwnd;
        if (_source is null && hwnd != IntPtr.Zero)
        {
            _source = HwndSource.FromHwnd(hwnd);
            _source?.AddHook(WndProc);
        }

        if (_hwnd == IntPtr.Zero || virtualKey == 0)
            return (false, "窗口句柄或按键无效");

        // MOD_NOREPEAT = 0x4000 prevents repeated firing when key is held down
        const uint modNoRepeat = 0x4000;
        if (NativeMethods.RegisterHotKey(_hwnd, HotkeyId, modifiers | modNoRepeat, virtualKey))
        {
            _isRegistered = true;
            return (true, null);
        }

        return (false, "快捷键已被其他程序占用，可在设置中修改");
    }

    public void Unregister()
    {
        if (_isRegistered && _hwnd != IntPtr.Zero)
        {
            NativeMethods.UnregisterHotKey(_hwnd, HotkeyId);
            _isRegistered = false;
        }
    }

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == NativeMethods.WM_HOTKEY && wParam.ToInt32() == HotkeyId)
        {
            HotkeyPressed?.Invoke(this, EventArgs.Empty);
            handled = true;
        }

        return IntPtr.Zero;
    }

    public void Dispose()
    {
        Unregister();
        if (_source is not null)
        {
            _source.RemoveHook(WndProc);
            _source = null;
        }
    }
}
