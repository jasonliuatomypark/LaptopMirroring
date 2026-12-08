using System.Windows.Interop;
using LaptopMirroring.Core.Hotkeys;

namespace LaptopMirroring.App.Services;

/// <summary>以 message-only 視窗接收 WM_HOTKEY（不依賴會被隱藏/關閉的主視窗）。</summary>
public sealed class HotkeyService : IDisposable
{
    private readonly HwndSource _source;
    private readonly HotkeyRegistrar _registrar;
    public event Action? Pressed;

    public HotkeyService()
    {
        var p = new HwndSourceParameters("LaptopMirroring.Hotkey") { ParentWindow = new IntPtr(-3), WindowStyle = 0 }; // HWND_MESSAGE
        _source = new HwndSource(p);
        _source.AddHook(WndProc);
        _registrar = new HotkeyRegistrar(_source.Handle);
    }

    public HotkeyGesture? Current => _registrar.Current;
    public int LastWin32Error => _registrar.LastWin32Error;

    public HotkeyRegisterResult Register(HotkeyGesture g) => _registrar.Register(g);
    public void Unregister() => _registrar.Unregister();

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (_registrar.IsOurMessage(msg, wParam)) { handled = true; Pressed?.Invoke(); }
        return IntPtr.Zero;
    }

    public void Dispose()
    {
        _registrar.Dispose();
        _source.RemoveHook(WndProc);
        _source.Dispose();
    }
}
