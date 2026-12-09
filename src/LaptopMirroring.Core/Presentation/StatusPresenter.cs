using LaptopMirroring.Core.Rendering;

namespace LaptopMirroring.Core.Presentation;

/// <summary>主視窗狀態（spec §4）。</summary>
public enum AppState { Ready, NoTeleprompter, Starting, Mirroring, Error }

/// <summary>錯誤代碼（spec §4.1）。</summary>
public enum ErrorCode { None, OutputLost, Capture, Unknown }

public enum StatusTone { Neutral, Warning, Success, Error }

/// <summary>鏡像中的細分狀態（E3.2 / spec v0.4 §4）。</summary>
public enum MirrorDetail
{
    Normal,
    /// <summary>W3b：PowerPoint 放映在讀稿機上（讀稿機看不到投影片）。</summary>
    SlideShowOnOutput,
    /// <summary>W3c：原地翻轉讀稿機上的投影片。</summary>
    InPlace,
}

public sealed record StatusView(string Title, string Message, StatusTone Tone);

/// <summary>把狀態轉成狀態列文案（純函式，方便測試與統一文案）。</summary>
public static class StatusPresenter
{
    public static StatusView Compute(AppState state, string outputShortName, FlipMode flip, ErrorCode error, bool cloned = false, MirrorDetail detail = MirrorDetail.Normal,
        string? cursorConfinedTo = null)
    {
        return state switch
        {
            AppState.Ready => new("準備就緒", $"按「開始鏡像」，畫面會{FlipVerb(flip)}後送到{outputShortName}。", StatusTone.Neutral),
            // E3.2：同步顯示時兩個螢幕畫面一樣，無法只翻轉讀稿機
            // spec v0.4 W2b：只留一行原因；Win + P 移到主按鈕下方提示列
            AppState.NoTeleprompter when cloned => new("讀稿機是「同步顯示」",
                "兩個螢幕顯示同一個畫面，無法只翻轉讀稿機。", StatusTone.Warning),
            AppState.NoTeleprompter => new("未偵測到讀稿機螢幕", "請接上讀稿機螢幕，並按 Win + P 選擇「延伸」", StatusTone.Warning),
            AppState.Starting => new("正在開始…", $"準備把畫面送到 {outputShortName}", StatusTone.Neutral),
            // PM 2026-12-08：狀態列不顯示 fps（桌面靜止時 fps 會接近 0，容易誤會），fps / 延遲只放在診斷資訊
            AppState.Mirroring when detail == MirrorDetail.SlideShowOnOutput => new("讀稿機上看不到投影片",
                "PowerPoint 把投影片放映到讀稿機，但讀稿機現在顯示的是筆電畫面。", StatusTone.Warning),
            AppState.Mirroring when detail == MirrorDetail.InPlace => new("鏡像中 · 投影片",
                "讀稿機正在顯示翻轉後的投影片。" + "\n" + "放映結束後會自動恢復翻轉筆電畫面。", StatusTone.Success),
            // E4：游標限制生效時加一行（spec §4 W3）
            AppState.Mirroring => new("鏡像中",
                $"{FlipModeText.Short(flip)}翻轉 → {outputShortName}" + (cursorConfinedTo is null ? "" : $"\n滑鼠已限制在{cursorConfinedTo}"),
                StatusTone.Success),
            AppState.Error => error switch
            {
                ErrorCode.OutputLost => new("讀稿機螢幕已中斷連線", "鏡像已自動停止。請檢查線材，接回後按「開始鏡像」。", StatusTone.Error),
                ErrorCode.Capture => new("無法擷取畫面", "顯示卡可能不支援目前的擷取方式。請按「重試」，仍失敗請按「詳細資訊」。", StatusTone.Error),
                _ => new("無法開始鏡像", "發生未預期的問題。請按「重試」，仍失敗請按「詳細資訊」。", StatusTone.Error),
            },
            _ => new("", "", StatusTone.Neutral)
        };
    }

    /// <summary>翻轉動詞：左右翻轉 / 上下翻轉 / 上下左右翻轉。</summary>
    public static string FlipVerb(FlipMode flip) => flip switch
    {
        FlipMode.Vertical => "上下翻轉",
        FlipMode.Both => "上下左右翻轉",
        _ => "左右翻轉",
    };

    /// <summary>系統匣 Tooltip：「讀稿機鏡像 — 鏡像中（顯示器 2）」。</summary>
    public static string TrayTooltip(AppState state, string outputShortName, bool cloned = false, MirrorDetail detail = MirrorDetail.Normal) => state switch
    {
        AppState.Mirroring when detail == MirrorDetail.SlideShowOnOutput => "讀稿機鏡像 — 讀稿機上看不到投影片",
        AppState.Mirroring when detail == MirrorDetail.InPlace => $"讀稿機鏡像 — 鏡像中（{outputShortName} 上的投影片）",
        AppState.NoTeleprompter when cloned => "讀稿機鏡像 — 讀稿機是同步顯示，請改成延伸",
        AppState.Mirroring => $"讀稿機鏡像 — 鏡像中（{outputShortName}）",
        AppState.Starting => "讀稿機鏡像 — 正在開始…",
        AppState.NoTeleprompter => "讀稿機鏡像 — 未偵測到讀稿機螢幕",
        AppState.Error => "讀稿機鏡像 — 發生錯誤",
        _ => "讀稿機鏡像 — 準備就緒",
    };

    /// <summary>系統匣選單的狀態標題列。</summary>
    public static string TrayHeader(AppState state, MirrorDetail detail = MirrorDetail.Normal) => state switch
    {
        AppState.Mirroring when detail == MirrorDetail.SlideShowOnOutput => "讀稿機鏡像 · 讀稿機上看不到投影片",
        AppState.Mirroring when detail == MirrorDetail.InPlace => "讀稿機鏡像 · 鏡像中（投影片）",
        AppState.Mirroring => "讀稿機鏡像 · 鏡像中",
        AppState.Starting => "讀稿機鏡像 · 正在開始…",
        AppState.NoTeleprompter => "讀稿機鏡像 · 未偵測到讀稿機",
        AppState.Error => "讀稿機鏡像 · 發生錯誤",
        _ => "讀稿機鏡像 · 準備就緒",
    };
}
