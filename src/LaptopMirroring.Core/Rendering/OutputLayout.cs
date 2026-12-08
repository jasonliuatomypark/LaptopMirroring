namespace LaptopMirroring.Core.Rendering;

/// <summary>R9 縮放方式。</summary>
public enum ScaleMode
{
    /// <summary>等比縮放（保留黑邊）。</summary>
    Fit,
    /// <summary>延展填滿（不保持比例）。</summary>
    Stretch,
    /// <summary>原始大小（不縮放；比讀稿機大時超出部分裁掉）。</summary>
    Original,
}

/// <summary>R9 對齊位置（九宮格）。</summary>
public enum OutputAlign
{
    TopLeft, Top, TopRight,
    Left, Center, Right,
    BottomLeft, Bottom, BottomRight,
}

public static class ScaleModeText
{
    public static string Long(ScaleMode m) => m switch
    {
        ScaleMode.Stretch => "延展填滿",
        ScaleMode.Original => "原始大小（不縮放）",
        _ => "等比縮放（保留黑邊）",
    };
}

/// <summary>
/// R9：輸出畫面在讀稿機螢幕上的位置（純數學，可單元測試）。
/// <para>
/// 對齊位置以「讀稿機使用者看到的畫面」為準：讀稿機玻璃反射會把螢幕再翻一次，
/// 所以水平翻轉時「靠左」要放在螢幕的右邊，使用者從玻璃看過去才是靠左（垂直翻轉同理）。
/// </para>
/// </summary>
public static class OutputLayout
{
    /// <summary>回傳 viewport (x, y, w, h)，單位為輸出螢幕像素；原始大小且比螢幕大時 x/y 可能是負數（D3D 會自動裁切）。</summary>
    public static (float x, float y, float w, float h) Compute(ScaleMode mode, OutputAlign align, FlipMode flip,
        float srcW, float srcH, float dstW, float dstH) =>
        Compute(mode, align, FlipMath.H(flip), FlipMath.V(flip), srcW, srcH, dstW, dstH);

    /// <summary>flipH/flipV 都是 false = 使用者看到的方向（設定頁預覽用）。</summary>
    public static (float x, float y, float w, float h) Compute(ScaleMode mode, OutputAlign align, bool flipH, bool flipV,
        float srcW, float srcH, float dstW, float dstH)
    {
        if (mode == ScaleMode.Stretch || srcW <= 0 || srcH <= 0) return (0, 0, dstW, dstH);

        float w, h;
        if (mode == ScaleMode.Original) { w = srcW; h = srcH; }
        else
        {
            float s = Math.Min(dstW / srcW, dstH / srcH);
            w = srcW * s; h = srcH * s;
        }

        var (ax, ay) = Anchor(align);                // 0 = 左/上、0.5 = 中、1 = 右/下（使用者看到的方向）
        if (flipH) ax = 1 - ax;                      // 換算成螢幕上的實際位置
        if (flipV) ay = 1 - ay;
        return ((dstW - w) * ax, (dstH - h) * ay, w, h);
    }

    public static (float x, float y) Anchor(OutputAlign a) => ((int)a % 3 * 0.5f, (int)a / 3 * 0.5f);
}
