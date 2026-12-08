using LaptopMirroring.Core.Diagnostics;
using static LaptopMirroring.Core.Native.Win32;

namespace LaptopMirroring.Core.Displays;

/// <summary>
/// E3.2：顯示拓撲。偵測「同步顯示（clone）」並可一鍵切換成「延伸」。
/// 切換用 SetDisplayConfig(SDC_TOPOLOGY_EXTEND | SDC_APPLY)：跟 Win + P 選「延伸」是同一個系統機制，
/// Windows 會套用它記住的延伸排列（解析度、左右位置）；不需要系統管理員權限。
/// </summary>
public static class DisplayTopology
{
    /// <summary>有任何一個桌面畫面同時輸出到兩個以上的實體螢幕 = 同步顯示。</summary>
    public static bool IsCloned(IEnumerable<DisplayInfo> displays) => displays.Any(d => d.TargetCount > 1);

    /// <summary>同步顯示中的螢幕名稱，例如「內建螢幕、Teleprompter」。</summary>
    public static string CloneDescription(IEnumerable<DisplayInfo> displays) =>
        string.Join("、", displays.Where(d => d.TargetCount > 1).SelectMany(d => d.TargetNames).Distinct());

    /// <summary>不實際套用，只問系統「能不能切成延伸」。</summary>
    public static bool CanExtend() => Call(SDC_VALIDATE | SDC_TOPOLOGY_EXTEND) == 0;

    /// <summary>切換成延伸。回傳 Win32 錯誤碼（0 = 成功）。畫面會閃一下（1–2 秒）。</summary>
    public static int Extend()
    {
        int r = Call(SDC_APPLY | SDC_TOPOLOGY_EXTEND);
        AppLog.Info($"切換成延伸模式：{(r == 0 ? "成功" : $"失敗 (win32 {r})")}");
        return r;
    }

    /// <summary>改回同步顯示（復原用）。</summary>
    public static int Clone()
    {
        int r = Call(SDC_APPLY | SDC_TOPOLOGY_CLONE);
        AppLog.Info($"切換成同步顯示：{(r == 0 ? "成功" : $"失敗 (win32 {r})")}");
        return r;
    }

    private static int Call(uint flags)
    {
        try { return SetDisplayConfig(0, IntPtr.Zero, 0, IntPtr.Zero, flags); }
        catch (Exception ex) when (ex is EntryPointNotFoundException or DllNotFoundException) { return -1; }
    }
}
