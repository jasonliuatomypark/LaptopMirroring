namespace LaptopMirroring.Core.Displays;

/// <summary>「自動猜對」：決定預設的來源與輸出螢幕（spec §3.1）。</summary>
public static class DisplaySelector
{
    public static (DisplayInfo? source, DisplayInfo? output) Choose(
        IReadOnlyList<DisplayInfo> displays, DisplayIdentity? savedSource, DisplayIdentity? savedOutput)
    {
        if (displays.Count == 0) return (null, null);

        var source = savedSource?.FindIn(displays)
                     ?? displays.FirstOrDefault(d => d.IsPrimary)
                     ?? displays.FirstOrDefault(d => d.IsInternal)
                     ?? displays[0];

        var candidates = OutputCandidates(displays, source);
        var output = savedOutput?.FindIn(candidates)
                     ?? candidates.FirstOrDefault(d => !d.IsInternal && !d.IsPrimary)
                     ?? candidates.FirstOrDefault();
        return (source, output);
    }

    /// <summary>輸出螢幕清單自動排除來源螢幕（spec §5.1）。</summary>
    public static IReadOnlyList<DisplayInfo> OutputCandidates(IReadOnlyList<DisplayInfo> displays, DisplayInfo? source) =>
        displays.Where(d => source == null || d.GdiName != source.GdiName).ToList();

    /// <summary>是否有可當讀稿機的第二個螢幕（只有一個螢幕或同步顯示時為 false → W2）。</summary>
    public static bool HasTeleprompterCandidate(IReadOnlyList<DisplayInfo> displays) => displays.Count >= 2;

    /// <summary>下拉選單顯示文字：「顯示器 1 · 內建螢幕 · 1920×1080」。</summary>
    public static string Label(DisplayInfo d)
    {
        string name = d.IsInternal ? "內建螢幕"
            : !string.IsNullOrWhiteSpace(d.FriendlyName) ? d.FriendlyName
            : "外接顯示器";
        return $"顯示器 {d.Number} · {name} · {d.Bounds.Width}×{d.Bounds.Height}";
    }
}
