using LaptopMirroring.Core.Displays;

namespace LaptopMirroring.App.ViewModels;

/// <summary>下拉選單項目。</summary>
public sealed class DisplayItem(DisplayInfo info, string? labelOverride = null)
{
    public DisplayInfo Info { get; } = info;
    /// <summary>labelOverride：原地翻轉時來源顯示「顯示器 2 · PowerPoint 放映」（spec v0.4 W3c）。</summary>
    public string Label { get; } = labelOverride ?? DisplaySelector.Label(info);
    public string ShortName => $"顯示器 {Info.Number}";
    public override string ToString() => Label;
}
