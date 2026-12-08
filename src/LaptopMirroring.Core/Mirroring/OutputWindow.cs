using System.Runtime.InteropServices;
using LaptopMirroring.Core.Diagnostics;
using LaptopMirroring.Core.Displays;
using static LaptopMirroring.Core.Native.Win32;

namespace LaptopMirroring.Core.Mirroring;

/// <summary>
/// 讀稿機螢幕上的原生 Win32 輸出視窗（spec §5.5）：無邊框全螢幕、置頂、不出現在工作列與 Alt+Tab、
/// 不搶焦點，並套用 WDA_EXCLUDEFROMCAPTURE 避免鏡中鏡。必須在建立它的執行緒上抽訊息。
/// </summary>
internal sealed class OutputWindow : IDisposable
{
    private const string ClassName = "LaptopMirroring.Output";
    private static readonly WndProc Proc = WindowProc; // 防止委派被 GC
    private static bool _registered;
    private static readonly object RegGate = new();

    public IntPtr Handle { get; private set; }
    public bool ExcludedFromCapture { get; private set; }

    public OutputWindow(PixelRect bounds)
    {
        EnsureClass();
        Handle = CreateWindowEx(WS_EX_TOPMOST | WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE, ClassName, "讀稿機鏡像輸出", WS_POPUP,
            bounds.Left, bounds.Top, bounds.Width, bounds.Height, IntPtr.Zero, IntPtr.Zero, GetModuleHandle(null), IntPtr.Zero);
        if (Handle == IntPtr.Zero) throw new InvalidOperationException($"CreateWindowEx 失敗 (win32 {Marshal.GetLastWin32Error()})");

        if (SetWindowDisplayAffinity(Handle, WDA_EXCLUDEFROMCAPTURE)) ExcludedFromCapture = true;
        else
        {
            AppLog.Info($"WDA_EXCLUDEFROMCAPTURE 失敗 (win32 {Marshal.GetLastWin32Error()})，改用 WDA_MONITOR");
            SetWindowDisplayAffinity(Handle, WDA_MONITOR);
        }
        ShowWindow(Handle, SW_SHOWNOACTIVATE);
    }

    private static void EnsureClass()
    {
        lock (RegGate)
        {
            if (_registered) return;
            var wc = new WNDCLASSEX
            {
                cbSize = (uint)Marshal.SizeOf<WNDCLASSEX>(),
                style = CS_HREDRAW | CS_VREDRAW,
                lpfnWndProc = Marshal.GetFunctionPointerForDelegate(Proc),
                hInstance = GetModuleHandle(null),
                hCursor = LoadCursor(IntPtr.Zero, (IntPtr)32512), // IDC_ARROW
                hbrBackground = GetStockObject(4), // BLACK_BRUSH
                lpszClassName = ClassName,
            };
            if (RegisterClassEx(ref wc) == 0) throw new InvalidOperationException($"RegisterClassEx 失敗 (win32 {Marshal.GetLastWin32Error()})");
            _registered = true;
        }
    }

    private static IntPtr WindowProc(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam)
    {
        switch (msg)
        {
            case WM_MOUSEACTIVATE: return (IntPtr)MA_NOACTIVATE;
            case WM_ERASEBKGND: return (IntPtr)1;
            case WM_CLOSE: return IntPtr.Zero; // 只能由程式關閉（例如 Alt+F4 不該讓它消失）
        }
        return DefWindowProc(hWnd, msg, wParam, lParam);
    }

    /// <summary>處理目前執行緒佇列中的所有訊息。</summary>
    public static void PumpMessages()
    {
        while (PeekMessage(out MSG m, IntPtr.Zero, 0, 0, PM_REMOVE))
        {
            TranslateMessage(ref m);
            DispatchMessage(ref m);
        }
    }

    /// <summary>
    /// E3.2：重新確認自己在最上層（其他程式也設成 topmost 時可能被蓋過）。可從任何執行緒呼叫；
    /// 用 SWP_ASYNCWINDOWPOS 不會卡住呼叫端，不搶焦點。
    /// </summary>
    public void ReassertTopmost()
    {
        if (Handle != IntPtr.Zero)
            SetWindowPos(Handle, HWND_TOPMOST, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE | SWP_NOOWNERZORDER | SWP_ASYNCWINDOWPOS);
    }

    public void Dispose()
    {
        if (Handle != IntPtr.Zero) { DestroyWindow(Handle); Handle = IntPtr.Zero; }
        PumpMessages();
    }
}
