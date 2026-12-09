using LaptopMirroring.Core.Displays;
using LaptopMirroring.Core.Hotkeys;
using LaptopMirroring.Core.Rendering;

namespace LaptopMirroring.Core.Settings;

/// <summary>使用者設定（R8：自動保存、下次沿用）。</summary>
public sealed class AppSettings
{
    public int Version { get; set; } = 1;
    public FlipMode Flip { get; set; } = FlipMode.Horizontal;
    public HotkeyGesture Hotkey { get; set; } = HotkeyGesture.Default;
    public DisplayIdentity? Source { get; set; }
    public DisplayIdentity? Output { get; set; }

    /// <summary>首次啟動的「右邊這台是讀稿機嗎？」提示是否已關閉（W5）。</summary>
    public bool FirstRunTipDismissed { get; set; }

    /// <summary>「仍在系統匣執行」通知是否已顯示過。</summary>
    public bool TrayHintShown { get; set; }

    /// <summary>E4 / R10：鏡像中把游標限制在來源螢幕（spec：預設開）。</summary>
    public bool ConfineCursor { get; set; } = true;

    /// <summary>E4.1：PowerPoint 放映跑到讀稿機時自動翻轉投影片（原地翻轉，預設開）。</summary>
    public bool AutoFlipSlideShow { get; set; } = true;

    /// <summary>R9 縮放方式（預設等比縮放）。</summary>
    public ScaleMode Scale { get; set; } = ScaleMode.Fit;

    /// <summary>R9 對齊位置（預設置中）。</summary>
    public OutputAlign Align { get; set; } = OutputAlign.Center;

    /// <summary>
    /// R8 子項：開機自動啟動時縮到系統匣（預設關，PM 決定）。
    /// 「開機自動啟動」本身以登錄檔 HKCU Run 為準，不存在這裡（使用者可能從工作管理員停用）。
    /// </summary>
    public bool StartMinimized { get; set; }
}
