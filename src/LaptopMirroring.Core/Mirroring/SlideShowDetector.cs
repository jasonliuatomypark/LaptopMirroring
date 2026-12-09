using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using LaptopMirroring.Core.Displays;
using static LaptopMirroring.Core.Native.Win32;

namespace LaptopMirroring.Core.Mirroring;

/// <summary>一個正在放映的簡報視窗，以及它所在的螢幕（GDI 名稱）。</summary>
public sealed record SlideShowWindow(IntPtr Handle, string App, string MonitorGdiName);

/// <summary>簡報放映對鏡像的影響。</summary>
public enum SlideShowAdvice
{
    /// <summary>沒有放映，或放映在來源螢幕（筆電），正常。</summary>
    None,
    /// <summary>放映跑到讀稿機螢幕：讀稿機上看到的是翻轉後的筆電畫面（簡報者檢視），不是投影片。</summary>
    OnOutput,
    /// <summary>原地翻轉中，但放映已經不在讀稿機上了：應該恢復成翻轉筆電畫面。</summary>
    InPlaceEnded,
}

/// <summary>
/// E3.2：偵測 PowerPoint 放映視窗（視窗類別 screenClass）在哪個螢幕。
/// 實測（PowerPoint 365，延伸模式）：放映預設跑到非主螢幕（= 讀稿機），簡報者檢視（PodiumParent）留在主螢幕，
/// 兩者都不是 topmost，所以我們的輸出視窗仍在最上層。
/// </summary>
public static class SlideShowDetector
{
    // PowerPoint 放映視窗類別；簡報者檢視是 PodiumParent（不需要處理）
    private static readonly string[] SlideShowClasses = ["screenClass"];

    public static IReadOnlyList<SlideShowWindow> Find()
    {
        var list = new List<SlideShowWindow>();
        var sb = new StringBuilder(64);
        EnumWindows((h, _) =>
        {
            if (!IsWindowVisible(h) || IsIconic(h)) return true;
            sb.Clear();
            GetClassName(h, sb, sb.Capacity);
            if (!SlideShowClasses.Contains(sb.ToString())) return true;
            GetWindowThreadProcessId(h, out uint pid);
            string app;
            try { using var p = Process.GetProcessById((int)pid); app = p.ProcessName; } catch { return true; }
            if (!app.Equals("POWERPNT", StringComparison.OrdinalIgnoreCase)) return true;
            string monitor = MonitorName(MonitorFromWindow(h, MONITOR_DEFAULTTONULL));
            if (monitor.Length > 0) list.Add(new SlideShowWindow(h, app, monitor));
            return true;
        }, IntPtr.Zero);
        return list;
    }

    private static string MonitorName(IntPtr hmon)
    {
        if (hmon == IntPtr.Zero) return "";
        var mi = new MONITORINFOEX { cbSize = (uint)Marshal.SizeOf<MONITORINFOEX>() };
        return GetMonitorInfo(hmon, ref mi) ? mi.szDevice : "";
    }

    /// <summary>純函式（方便測試）：依放映位置與目前模式給建議。</summary>
    public static SlideShowAdvice Evaluate(IEnumerable<SlideShowWindow> shows, string outputGdiName, bool inPlace)
    {
        bool onOutput = shows.Any(s => string.Equals(s.MonitorGdiName, outputGdiName, StringComparison.OrdinalIgnoreCase));
        if (inPlace) return onOutput ? SlideShowAdvice.None : SlideShowAdvice.InPlaceEnded;
        return onOutput ? SlideShowAdvice.OnOutput : SlideShowAdvice.None;
    }

    /// <summary>
    /// E4.1（PM 決定）：放映出現在讀稿機時要怎麼處理。
    /// 設定開啟且輸出視窗排除擷取（WDA_EXCLUDEFROMCAPTURE）→ 自動原地翻轉；否則維持提示（方法 A/B）。
    /// </summary>
    public static SlideShowAction Decide(SlideShowAdvice advice, bool autoFlipEnabled, bool excludedFromCapture) => advice switch
    {
        SlideShowAdvice.OnOutput => autoFlipEnabled && excludedFromCapture ? SlideShowAction.AutoInPlace : SlideShowAction.Prompt,
        SlideShowAdvice.InPlaceEnded => SlideShowAction.RestoreNormal,
        _ => SlideShowAction.None,
    };
}

public enum SlideShowAction
{
    None,
    /// <summary>自動切換成原地翻轉（不跳對話框）。</summary>
    AutoInPlace,
    /// <summary>提示使用者（系統匣通知＋W3b 狀態卡、方法 A/B）。</summary>
    Prompt,
    /// <summary>原地翻轉中放映結束或離開讀稿機 → 恢復翻轉筆電畫面。</summary>
    RestoreNormal,
}
