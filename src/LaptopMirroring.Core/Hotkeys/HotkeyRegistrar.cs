using System.Runtime.InteropServices;
using static LaptopMirroring.Core.Native.Win32;

namespace LaptopMirroring.Core.Hotkeys;

public enum HotkeyRegisterResult { Ok, AlreadyRegistered, Invalid, Failed }

/// <summary>RegisterHotKey 的薄封裝。hwnd 需由 UI 層提供（訊息視窗），WM_HOTKEY 也由 UI 層接收。</summary>
public sealed class HotkeyRegistrar : IDisposable
{
    private readonly IntPtr _hwnd;
    private readonly int _id;
    public HotkeyGesture? Current { get; private set; }
    public int LastWin32Error { get; private set; }

    public HotkeyRegistrar(IntPtr hwnd, int id = 0x4C4D) { _hwnd = hwnd; _id = id; }

    public HotkeyRegisterResult Register(HotkeyGesture gesture)
    {
        Unregister();
        if (!gesture.IsValid) return HotkeyRegisterResult.Invalid;
        if (RegisterHotKey(_hwnd, _id, (uint)gesture.Modifiers | MOD_NOREPEAT, gesture.VirtualKey))
        {
            Current = gesture;
            LastWin32Error = 0;
            return HotkeyRegisterResult.Ok;
        }
        LastWin32Error = Marshal.GetLastWin32Error();
        return LastWin32Error == ERROR_HOTKEY_ALREADY_REGISTERED ? HotkeyRegisterResult.AlreadyRegistered : HotkeyRegisterResult.Failed;
    }

    public void Unregister()
    {
        if (Current == null) return;
        UnregisterHotKey(_hwnd, _id);
        Current = null;
    }

    public bool IsOurMessage(int msg, IntPtr wParam) => msg == WM_HOTKEY && wParam.ToInt32() == _id;

    public void Dispose() => Unregister();
}
