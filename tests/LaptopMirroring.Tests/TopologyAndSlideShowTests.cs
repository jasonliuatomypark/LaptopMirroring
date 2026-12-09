using LaptopMirroring.Core.Displays;
using LaptopMirroring.Core.Mirroring;
using LaptopMirroring.Core.Presentation;
using LaptopMirroring.Core.Rendering;
using Xunit;

namespace LaptopMirroring.Tests;

public class TopologyAndSlideShowTests
{
    private static DisplayInfo D(int n, int targets = 1, params string[] names) => new()
    {
        GdiName = $@"\.\DISPLAY{n}", Bounds = new PixelRect(0, 0, 2880, 1620), IsPrimary = n == 1,
        TargetCount = targets, TargetNames = names,
    };

    [Fact]
    public void Clone_detected_when_one_source_drives_two_targets()
    {
        // 使用者實機情境：只看到 DISPLAY1，但它同時輸出到筆電面板與讀稿機
        var displays = new[] { D(1, 2, "內建螢幕", "Teleprompter") };
        Assert.True(DisplayTopology.IsCloned(displays));
        Assert.Equal("內建螢幕、Teleprompter", DisplayTopology.CloneDescription(displays));
        Assert.False(DisplaySelector.HasTeleprompterCandidate(displays));
    }

    [Fact]
    public void Extended_is_not_clone()
    {
        Assert.False(DisplayTopology.IsCloned([D(1), D(2)]));
        Assert.False(DisplayTopology.IsCloned([D(1)]));
    }

    [Fact]
    public void Status_guides_to_extend_when_cloned()
    {
        var v = StatusPresenter.Compute(AppState.NoTeleprompter, "", FlipMode.Horizontal, ErrorCode.None, cloned: true);
        Assert.Contains("同步顯示", v.Title);
        Assert.Equal("兩個螢幕顯示同一個畫面，無法只翻轉讀稿機。", v.Message); // W2b：只留一行
        Assert.Equal(StatusTone.Warning, v.Tone);
        // 沒接讀稿機（不是 clone）維持原文案
        Assert.Equal("未偵測到讀稿機螢幕", StatusPresenter.Compute(AppState.NoTeleprompter, "", FlipMode.Horizontal, ErrorCode.None).Title);
    }

    [Fact]
    public void Status_in_place_W3c()
    {
        var v = StatusPresenter.Compute(AppState.Mirroring, "顯示器 2", FlipMode.Horizontal, ErrorCode.None, detail: MirrorDetail.InPlace);
        Assert.Equal("鏡像中 · 投影片", v.Title);
        Assert.Equal(StatusTone.Success, v.Tone);
    }

    [Fact]
    public void Status_slideshow_on_output_is_warning_W3b()
    {
        var v = StatusPresenter.Compute(AppState.Mirroring, "顯示器 2", FlipMode.Horizontal, ErrorCode.None, detail: MirrorDetail.SlideShowOnOutput);
        Assert.Equal("讀稿機上看不到投影片", v.Title);
        Assert.Equal(StatusTone.Warning, v.Tone);
    }

    private const string Out = @"\.\DISPLAY2";
    private static SlideShowWindow Show(string mon) => new(new IntPtr(1), "POWERPNT", mon);

    [Fact]
    public void Slideshow_on_teleprompter_is_flagged()
    {
        Assert.Equal(SlideShowAdvice.OnOutput, SlideShowDetector.Evaluate([Show(@"\.\display2")], Out, inPlace: false));
    }

    [Fact]
    public void Slideshow_on_laptop_or_none_is_fine()
    {
        Assert.Equal(SlideShowAdvice.None, SlideShowDetector.Evaluate([Show(@"\.\DISPLAY1")], Out, inPlace: false));
        Assert.Equal(SlideShowAdvice.None, SlideShowDetector.Evaluate([], Out, inPlace: false));
    }

    [Fact]
    public void In_place_reverts_when_slideshow_leaves_teleprompter()
    {
        Assert.Equal(SlideShowAdvice.None, SlideShowDetector.Evaluate([Show(Out)], Out, inPlace: true));
        Assert.Equal(SlideShowAdvice.InPlaceEnded, SlideShowDetector.Evaluate([], Out, inPlace: true));
        Assert.Equal(SlideShowAdvice.InPlaceEnded, SlideShowDetector.Evaluate([Show(@"\.\DISPLAY1")], Out, inPlace: true));
    }

    // ---- E4.1：自動原地翻轉 ----

    [Theory]
    [InlineData(true, true, SlideShowAction.AutoInPlace)]  // 預設：設定開＋排除擷取 → 自動翻轉，不跳對話框
    [InlineData(false, true, SlideShowAction.Prompt)]      // 設定關 → 維持提示（方法 A/B）
    [InlineData(true, false, SlideShowAction.Prompt)]      // 不支援排除擷取 → 不自動切換（避免鏡中鏡）
    [InlineData(false, false, SlideShowAction.Prompt)]
    public void Decide_SlideShowOnOutput(bool auto, bool excluded, SlideShowAction expected)
        => Assert.Equal(expected, SlideShowDetector.Decide(SlideShowAdvice.OnOutput, auto, excluded));

    [Theory]
    [InlineData(true, true)]
    [InlineData(false, false)]
    public void Decide_InPlaceEnded_AlwaysRestores(bool auto, bool excluded)
        => Assert.Equal(SlideShowAction.RestoreNormal, SlideShowDetector.Decide(SlideShowAdvice.InPlaceEnded, auto, excluded));

    [Fact]
    public void Decide_NoSlideShow_DoesNothing()
        => Assert.Equal(SlideShowAction.None, SlideShowDetector.Decide(SlideShowAdvice.None, true, true));

    [Fact]
    public void AutoFlip_FullCycle()
    {
        // 放映出現在讀稿機 → 自動原地翻轉 → 放映中不動作 → 結束放映 → 恢復
        var a1 = SlideShowDetector.Evaluate([Show(Out)], Out, inPlace: false);
        Assert.Equal(SlideShowAction.AutoInPlace, SlideShowDetector.Decide(a1, true, true));
        var a2 = SlideShowDetector.Evaluate([Show(Out)], Out, inPlace: true);
        Assert.Equal(SlideShowAction.None, SlideShowDetector.Decide(a2, true, true));
        var a3 = SlideShowDetector.Evaluate([], Out, inPlace: true);
        Assert.Equal(SlideShowAction.RestoreNormal, SlideShowDetector.Decide(a3, true, true));
    }

    [Fact]
    public void AutoFlipSlideShow_DefaultsOn()
        => Assert.True(new LaptopMirroring.Core.Settings.AppSettings().AutoFlipSlideShow);
}
