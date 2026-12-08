using System.Numerics;

namespace LaptopMirroring.Core.Rendering;

/// <summary>翻轉相關的純數學（可單元測試）。</summary>
public static class FlipMath
{
    public static bool H(FlipMode f) => f is FlipMode.Horizontal or FlipMode.Both;
    public static bool V(FlipMode f) => f is FlipMode.Vertical or FlipMode.Both;

    /// <summary>翻轉後的 UV：u0/u1 對調 = 水平翻轉，v0/v1 對調 = 垂直翻轉。</summary>
    public static Vector4 Uv(FlipMode f, float u0, float v0, float u1, float v1) =>
        new(H(f) ? u1 : u0, V(f) ? v1 : v0, H(f) ? u0 : u1, V(f) ? v0 : v1);

    /// <summary>游標在原始畫面上的矩形（像素）→ 翻轉後在輸出 viewport 的 NDC 矩形 (x0, y0, x1, y1)。</summary>
    public static Vector4 CursorNdc(FlipMode f, float srcW, float srcH, float x, float y, float w, float h)
    {
        float x0 = x / srcW, y0 = y / srcH, x1 = (x + w) / srcW, y1 = (y + h) / srcH;
        if (H(f)) (x0, x1) = (1 - x1, 1 - x0);
        if (V(f)) (y0, y1) = (1 - y1, 1 - y0);
        return new Vector4(x0 * 2 - 1, 1 - y0 * 2, x1 * 2 - 1, 1 - y1 * 2);
    }

    /// <summary>等比縮放置中的 viewport (x, y, w, h)。其他縮放方式見 <see cref="OutputLayout"/>。</summary>
    public static (float x, float y, float w, float h) Fit(float srcW, float srcH, float dstW, float dstH)
    {
        float s = Math.Min(dstW / srcW, dstH / srcH);
        float w = srcW * s, h = srcH * s;
        return ((dstW - w) / 2f, (dstH - h) / 2f, w, h);
    }
}
