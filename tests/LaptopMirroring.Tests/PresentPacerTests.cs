using LaptopMirroring.Core.Mirroring;
using Xunit;

namespace LaptopMirroring.Tests;

public class PresentPacerTests
{
    [Fact]
    public void Idle_waits_normally()
    {
        var p = new PresentPacer(60);
        Assert.Equal(16, p.AcquireTimeoutMs(0));
        Assert.False(p.ShouldPresent(0));
    }

    [Fact]
    public void First_event_presents_immediately()
    {
        var p = new PresentPacer(60);
        p.MarkDirty(newFrame: true);
        Assert.True(p.ShouldPresent(1000));
        Assert.Equal(0, p.AcquireTimeoutMs(1000));
    }

    [Fact]
    public void Events_within_one_refresh_are_coalesced()
    {
        // 讀稿機 60Hz（週期 16.7ms），游標每 2ms 更新一次
        var p = new PresentPacer(60);
        p.MarkDirty(false); p.OnPresented(0);
        int presents = 0;
        for (double t = 2; t <= 100; t += 2)
        {
            p.MarkDirty(false);
            if (p.ShouldPresent(t)) { p.OnPresented(t); presents++; }
        }
        Assert.InRange(presents, 6, 7);             // 100ms 內最多約 6–7 次，而不是 50 次
        Assert.True(p.Coalesced >= 40);
    }

    [Fact]
    public void Waits_only_until_next_slot_while_dirty()
    {
        var p = new PresentPacer(60);              // 間隔 16.67 × 0.9 = 15ms
        p.MarkDirty(false); p.OnPresented(0);
        p.MarkDirty(true);
        Assert.False(p.ShouldPresent(5));
        Assert.InRange(p.AcquireTimeoutMs(5), 10, 11); // 無條件進位
        Assert.True(p.ShouldPresent(15.1));
        Assert.True(p.HasNewFrame);
        p.OnPresented(15.1);
        Assert.False(p.HasNewFrame);
        Assert.False(p.Dirty);
    }

    [Fact]
    public void Unknown_refresh_does_not_throttle()
    {
        var p = new PresentPacer(0);
        p.MarkDirty(false); p.OnPresented(0);
        p.MarkDirty(false);
        Assert.True(p.ShouldPresent(0.1));
    }

    [Fact]
    public void Laptop_120_to_teleprompter_60_halves_presents()
    {
        var p = new PresentPacer(60);
        int presents = 0;
        for (int i = 0; i < 120; i++)               // 1 秒內 120 張新畫面（每 8.33ms）
        {
            double t = i * 1000.0 / 120;
            p.MarkDirty(true);
            if (p.ShouldPresent(t)) { p.OnPresented(t); presents++; }
        }
        Assert.InRange(presents, 58, 62);
    }
}
