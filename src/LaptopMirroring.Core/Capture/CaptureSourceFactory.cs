using LaptopMirroring.Core.Diagnostics;

namespace LaptopMirroring.Core.Capture;

/// <summary>擷取方式偏好：Auto = DDA 優先、失敗自動改用 WGC（隱藏參數 --capture dda|wgc 可強制）。</summary>
public enum CapturePreference { Auto, Dda, Wgc }

public sealed record CaptureRequest(string SourceGdiName, string? TargetGdiName = null, CapturePreference Preference = CapturePreference.Auto);

/// <summary>建立擷取來源的結果：來源本身＋「為什麼選它」（寫進 log 與診斷資訊）。</summary>
public sealed record CaptureSelection(ICaptureSource Source, string Reason);

/// <summary>
/// 依序嘗試擷取方式：Desktop Duplication（延遲最低）→ 失敗（DXGI_ERROR_UNSUPPORTED、跨 GPU 的 E_INVALIDARG、
/// 找不到 output 等）時自動改用 Windows.Graphics.Capture。建立函式可注入，方便單元測試切換邏輯。
/// </summary>
public sealed class CaptureSourceFactory(
    Func<CaptureRequest, ICaptureSource> createDda,
    Func<CaptureRequest, ICaptureSource> createWgc,
    Func<bool> isWgcSupported)
{
    public static CaptureSourceFactory Default { get; } = new(
        r => new DuplicationCaptureSource(r.SourceGdiName),
        // WGC 的 D3D 裝置建在驅動讀稿機螢幕的 GPU 上，避免再多一次跨 GPU 呈現
        r => new WgcCaptureSource(r.SourceGdiName, r.TargetGdiName),
        () => WgcCaptureSource.IsSupported);

    public CaptureSelection Create(CaptureRequest request)
    {
        switch (request.Preference)
        {
            case CapturePreference.Wgc:
                return Log(new(createWgc(request), "依參數 --capture wgc 強制使用 Windows.Graphics.Capture"));
            case CapturePreference.Dda:
                return Log(new(createDda(request), "依參數 --capture dda 強制使用 Desktop Duplication"));
        }

        try
        {
            return Log(new(createDda(request), "預設（延遲最低）"));
        }
        catch (CaptureUnavailableException ddaError)
        {
            string why = $"Desktop Duplication 失敗（0x{ddaError.HResult32:X8} {HResultName(ddaError.HResult32)}：{ddaError.Message}）";
            AppLog.Info(why);
            if (!isWgcSupported())
                throw new CaptureUnavailableException($"{why}，且此 Windows 不支援 Windows.Graphics.Capture 備案", ddaError.HResult32, ddaError);
            try
            {
                return Log(new(createWgc(request), $"{why} → 自動改用 Windows.Graphics.Capture"));
            }
            catch (CaptureUnavailableException wgcError)
            {
                throw new CaptureUnavailableException($"{why}；Windows.Graphics.Capture 也失敗（{wgcError.Message}）", wgcError.HResult32, wgcError);
            }
        }
    }

    private static CaptureSelection Log(CaptureSelection s)
    {
        AppLog.Info($"擷取來源：{s.Source.BackendName}（{s.Reason}）{(string.IsNullOrEmpty(s.Source.Notes) ? "" : "；" + s.Source.Notes)}");
        return s;
    }

    public static string HResultName(int hr) => hr switch
    {
        Native.Win32.DXGI_ERROR_UNSUPPORTED => "DXGI_ERROR_UNSUPPORTED",
        Native.Win32.DXGI_ERROR_NOT_CURRENTLY_AVAILABLE => "DXGI_ERROR_NOT_CURRENTLY_AVAILABLE",
        Native.Win32.DXGI_ERROR_ACCESS_LOST => "DXGI_ERROR_ACCESS_LOST",
        Native.Win32.DXGI_ERROR_DEVICE_REMOVED => "DXGI_ERROR_DEVICE_REMOVED",
        Native.Win32.E_ACCESSDENIED => "E_ACCESSDENIED",
        Native.Win32.E_INVALIDARG => "E_INVALIDARG（多半是跨 GPU）",
        _ => ""
    };

    public static CapturePreference ParsePreference(string? value) => value?.ToLowerInvariant() switch
    {
        "wgc" => CapturePreference.Wgc,
        "dda" => CapturePreference.Dda,
        _ => CapturePreference.Auto,
    };
}
