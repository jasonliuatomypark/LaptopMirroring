using LaptopMirroring.Core.Displays;
using LaptopMirroring.Core.Native;

namespace LaptopMirroring.Core.Input;

/// <summary>游標限制的系統呼叫（抽出來方便單元測試）。</summary>
public interface ICursorClipApi
{
    /// <summary>null = 解除限制。</summary>
    bool SetClip(PixelRect? rect);
    /// <summary>目前的限制範圍；沒有限制時系統會回傳整個虛擬桌面。</summary>
    PixelRect? GetClip();
}

public sealed class Win32CursorClipApi : ICursorClipApi
{
    public static readonly Win32CursorClipApi Instance = new();

    public bool SetClip(PixelRect? rect)
    {
        if (rect is not { } r) return Win32.ClipCursor(IntPtr.Zero);
        var rc = new Win32.RECT { Left = r.Left, Top = r.Top, Right = r.Left + r.Width, Bottom = r.Top + r.Height };
        return Win32.ClipCursor(ref rc);
    }

    public PixelRect? GetClip() =>
        Win32.GetClipCursor(out var rc) ? new PixelRect(rc.Left, rc.Top, rc.Right - rc.Left, rc.Bottom - rc.Top) : null;
}

/// <summary>
/// E4 / R10：鏡像中把游標限制在來源螢幕。
/// <para>
/// 實測（Win11 26300）：只要前景視窗改變（工作切換、開新程式），以及 UAC／鎖定畫面切換桌面後，
/// 系統都會重設 ClipCursor。所以需要兩層保護：
/// (1) App 端用 <see cref="ForegroundWatcher"/> 在前景／桌面切換時馬上呼叫 <see cref="Reassert"/>；
/// (2) 每 <see cref="DefaultInterval"/> 輪詢一次 GetClipCursor，作為備援看門狗。
/// </para>
/// <para>
/// 解除：<see cref="Release"/>（停止鏡像）、<see cref="Dispose"/>、<see cref="EmergencyRelease"/>（ProcessExit／未處理例外）。
/// 程序被強制結束時無法執行任何程式碼，但下一次前景切換時系統就會自動重設，不會一直卡住。
/// </para>
/// </summary>
public sealed class CursorConfiner : IDisposable
{
    public static readonly TimeSpan DefaultInterval = TimeSpan.FromMilliseconds(200);

    private static int s_engaged; // 給 EmergencyRelease 判斷：只有我們設過才解除，不動別人的限制

    private readonly ICursorClipApi _api;
    private readonly object _gate = new();
    private readonly Timer? _timer;
    private readonly TimeSpan _interval;
    private PixelRect? _target;
    private bool _disposed;

    public CursorConfiner(ICursorClipApi? api = null, TimeSpan? interval = null, bool useTimer = true)
    {
        _api = api ?? Win32CursorClipApi.Instance;
        _interval = interval ?? DefaultInterval;
        if (useTimer) _timer = new Timer(_ => Reassert("看門狗"), null, Timeout.Infinite, Timeout.Infinite);
    }

    /// <summary>每次重新套用時通知（原因）。用於 log 與診斷。</summary>
    public event Action<string>? Reapplied;

    public PixelRect? Target { get { lock (_gate) return _target; } }
    public bool IsEngaged => Target != null;
    /// <summary>本次鏡像中被系統重設、由我們重新套用的次數。</summary>
    public int ReapplyCount { get; private set; }

    public void Engage(PixelRect bounds)
    {
        lock (_gate)
        {
            if (_disposed) return;
            if (_target != bounds) ReapplyCount = 0;
            _target = bounds;
            _api.SetClip(bounds);
            Interlocked.Exchange(ref s_engaged, 1);
            _timer?.Change(_interval, _interval);
        }
    }

    public void Release()
    {
        lock (_gate)
        {
            _timer?.Change(Timeout.Infinite, Timeout.Infinite);
            if (_target == null) return;
            _target = null;
            _api.SetClip(null);
            Interlocked.Exchange(ref s_engaged, 0);
        }
    }

    /// <summary>若限制被系統重設就重新套用。回傳 true 代表有重新套用。</summary>
    public bool Reassert(string reason)
    {
        lock (_gate)
        {
            if (_target is not { } t || _disposed) return false;
            if (_api.GetClip() == t) return false;
            if (!_api.SetClip(t)) return false; // 安全桌面（UAC 提示中）會失敗，等回到一般桌面再套用
            ReapplyCount++;
        }
        Reapplied?.Invoke(reason);
        return true;
    }

    /// <summary>ProcessExit／未處理例外時呼叫：只在我們有設定限制時解除。</summary>
    public static void EmergencyRelease()
    {
        if (Interlocked.Exchange(ref s_engaged, 0) == 1) Win32.ClipCursor(IntPtr.Zero);
    }

    public void Dispose()
    {
        try { Release(); }
        finally
        {
            lock (_gate) _disposed = true;
            _timer?.Dispose();
        }
    }
}

/// <summary>
/// 監看前景視窗切換與桌面切換（UAC、鎖定畫面），觸發時呼叫 callback。
/// 必須在有訊息迴圈的執行緒（WPF UI 執行緒）建立。
/// </summary>
public sealed class ForegroundWatcher : IDisposable
{
    private readonly Win32.WinEventProc _proc; // 保留參考，避免被 GC
    private readonly IntPtr _hookFg, _hookDesk;

    public ForegroundWatcher(Action<string> onChange)
    {
        _proc = (_, evt, _, _, _, _, _) => onChange(evt == Win32.EVENT_SYSTEM_DESKTOPSWITCH ? "桌面切換" : "前景切換");
        _hookFg = Win32.SetWinEventHook(Win32.EVENT_SYSTEM_FOREGROUND, Win32.EVENT_SYSTEM_FOREGROUND, IntPtr.Zero, _proc, 0, 0, Win32.WINEVENT_OUTOFCONTEXT);
        _hookDesk = Win32.SetWinEventHook(Win32.EVENT_SYSTEM_DESKTOPSWITCH, Win32.EVENT_SYSTEM_DESKTOPSWITCH, IntPtr.Zero, _proc, 0, 0, Win32.WINEVENT_OUTOFCONTEXT);
    }

    public bool IsActive => _hookFg != IntPtr.Zero;

    public void Dispose()
    {
        if (_hookFg != IntPtr.Zero) Win32.UnhookWinEvent(_hookFg);
        if (_hookDesk != IntPtr.Zero) Win32.UnhookWinEvent(_hookDesk);
    }
}

/// <summary>何時該限制游標（純邏輯，方便測試）。</summary>
public static class CursorConfinePolicy
{
    /// <summary>鏡像中、設定開啟、不是原地翻轉（來源 = 讀稿機時限制在讀稿機會讓使用者無法操作筆電）。</summary>
    public static bool ShouldConfine(bool settingEnabled, bool mirroring, bool inPlace, PixelRect? sourceBounds) =>
        settingEnabled && mirroring && !inPlace && sourceBounds is { Width: > 0, Height: > 0 };
}
