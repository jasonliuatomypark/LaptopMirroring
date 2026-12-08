using LaptopMirroring.Core.Displays;
using LaptopMirroring.Core.Input;
using LaptopMirroring.Core.Presentation;
using LaptopMirroring.Core.Rendering;

namespace LaptopMirroring.Tests;

public class CursorConfinerTests
{
    private static readonly PixelRect Desktop = new(0, 0, 5120, 1440);
    private static readonly PixelRect Laptop = new(0, 0, 2560, 1440);

    /// <summary>模擬系統：沒限制時 GetClip 回傳整個虛擬桌面；可模擬「系統重設」。</summary>
    private sealed class FakeClip : ICursorClipApi
    {
        public PixelRect Current = Desktop;
        public int SetCalls;
        public bool FailSet;
        public bool SetClip(PixelRect? rect)
        {
            SetCalls++;
            if (FailSet) return false;
            Current = rect ?? Desktop;
            return true;
        }
        public PixelRect? GetClip() => Current;
        public void SystemReset() => Current = Desktop;
    }

    [Fact]
    public void Engage_and_release()
    {
        var api = new FakeClip();
        using var c = new CursorConfiner(api, useTimer: false);
        c.Engage(Laptop);
        Assert.Equal(Laptop, api.Current);
        Assert.True(c.IsEngaged);
        c.Release();
        Assert.Equal(Desktop, api.Current);
        Assert.False(c.IsEngaged);
    }

    [Fact]
    public void Reassert_reapplies_only_after_system_reset()
    {
        var api = new FakeClip();
        using var c = new CursorConfiner(api, useTimer: false);
        string? reason = null;
        c.Reapplied += r => reason = r;
        c.Engage(Laptop);

        Assert.False(c.Reassert("看門狗"));        // 還在限制中 → 不動
        api.SystemReset();                          // 例如前景切換、UAC
        Assert.True(c.Reassert("前景切換"));
        Assert.Equal(Laptop, api.Current);
        Assert.Equal(1, c.ReapplyCount);
        Assert.Equal("前景切換", reason);
    }

    [Fact]
    public void Reassert_does_nothing_when_released()
    {
        var api = new FakeClip();
        using var c = new CursorConfiner(api, useTimer: false);
        c.Engage(Laptop);
        c.Release();
        api.SystemReset();
        Assert.False(c.Reassert("看門狗"));
        Assert.Equal(Desktop, api.Current);
    }

    [Fact]
    public void Reassert_failure_on_secure_desktop_is_not_counted()
    {
        var api = new FakeClip();
        using var c = new CursorConfiner(api, useTimer: false);
        c.Engage(Laptop);
        api.SystemReset();
        api.FailSet = true;                         // UAC 安全桌面上 ClipCursor 會失敗
        Assert.False(c.Reassert("看門狗"));
        Assert.Equal(0, c.ReapplyCount);
        api.FailSet = false;                        // 回到一般桌面
        Assert.True(c.Reassert("桌面切換"));
    }

    [Fact]
    public void Dispose_releases_even_without_explicit_release()
    {
        var api = new FakeClip();
        var c = new CursorConfiner(api, useTimer: false);
        c.Engage(Laptop);
        c.Dispose();
        Assert.Equal(Desktop, api.Current);
        c.Engage(Laptop);                           // Dispose 之後不能再套用
        Assert.Equal(Desktop, api.Current);
    }

    [Fact]
    public void Watchdog_timer_reapplies()
    {
        var api = new FakeClip();
        using var c = new CursorConfiner(api, TimeSpan.FromMilliseconds(20));
        using var hit = new ManualResetEventSlim();
        c.Reapplied += _ => hit.Set();
        c.Engage(Laptop);
        api.SystemReset();
        Assert.True(hit.Wait(2000));
        Assert.Equal(Laptop, api.Current);
    }

    [Theory]
    [InlineData(true, true, false, true)]
    [InlineData(false, true, false, false)]   // 設定關閉
    [InlineData(true, false, false, false)]   // 沒在鏡像
    [InlineData(true, true, true, false)]     // 原地翻轉（來源 = 讀稿機）不限制
    public void Policy(bool setting, bool mirroring, bool inPlace, bool expected) =>
        Assert.Equal(expected, CursorConfinePolicy.ShouldConfine(setting, mirroring, inPlace, Laptop));

    [Fact]
    public void Policy_requires_bounds() =>
        Assert.False(CursorConfinePolicy.ShouldConfine(true, true, false, null));

    [Fact]
    public void Status_shows_confined_line()
    {
        var v = StatusPresenter.Compute(AppState.Mirroring, "顯示器 2", FlipMode.Horizontal, ErrorCode.None, cursorConfinedTo: "筆電螢幕");
        Assert.Equal("水平翻轉 → 顯示器 2\n滑鼠已限制在筆電螢幕", v.Message);
        var off = StatusPresenter.Compute(AppState.Mirroring, "顯示器 2", FlipMode.Horizontal, ErrorCode.None);
        Assert.Equal("水平翻轉 → 顯示器 2", off.Message);
    }
}
