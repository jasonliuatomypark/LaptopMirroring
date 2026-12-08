namespace LaptopMirroring.Core.Rendering;

public enum FlipMode { Horizontal, Vertical, Both }

public static class FlipModeText
{
    /// <summary>頁尾／系統匣顯示用的短名稱。</summary>
    public static string Short(FlipMode f) => f switch
    {
        FlipMode.Horizontal => "水平",
        FlipMode.Vertical => "垂直",
        FlipMode.Both => "水平＋垂直",
        _ => f.ToString()
    };

    /// <summary>設定頁卡片標題。</summary>
    public static string Long(FlipMode f) => f switch
    {
        FlipMode.Horizontal => "水平（左右）",
        FlipMode.Vertical => "垂直（上下）",
        FlipMode.Both => "水平＋垂直",
        _ => f.ToString()
    };
}
