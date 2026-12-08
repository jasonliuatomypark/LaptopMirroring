using LaptopMirroring.Core.Rendering;
using LaptopMirroring.Core.Settings;
using LaptopMirroring.Core.Startup;
using Microsoft.Win32;

namespace LaptopMirroring.Tests;

public class OutputLayoutTests
{
    // 來源 1920×1080（16:9）→ 讀稿機 1024×768（4:3）
    private const float SW = 1920, SH = 1080, DW = 1024, DH = 768;

    [Fact]
    public void Fit_center_letterboxes()
    {
        var (x, y, w, h) = OutputLayout.Compute(ScaleMode.Fit, OutputAlign.Center, flipH: false, flipV: false, SW, SH, DW, DH);
        Assert.Equal((0f, 96f, 1024f, 576f), (x, y, w, h));
    }

    [Fact]
    public void Fit_matches_legacy_FlipMath_Fit()
    {
        var a = OutputLayout.Compute(ScaleMode.Fit, OutputAlign.Center, FlipMode.Horizontal, SW, SH, DW, DH);
        Assert.Equal(FlipMath.Fit(SW, SH, DW, DH), a);
    }

    [Fact]
    public void Stretch_fills_and_ignores_align()
    {
        foreach (var al in Enum.GetValues<OutputAlign>())
            Assert.Equal((0f, 0f, DW, DH), OutputLayout.Compute(ScaleMode.Stretch, al, FlipMode.Both, SW, SH, DW, DH));
    }

    [Fact]
    public void Fit_top_and_bottom()
    {
        Assert.Equal(0f, OutputLayout.Compute(ScaleMode.Fit, OutputAlign.Top, false, false, SW, SH, DW, DH).y);
        Assert.Equal(192f, OutputLayout.Compute(ScaleMode.Fit, OutputAlign.Bottom, false, false, SW, SH, DW, DH).y);
    }

    [Fact]
    public void Original_smaller_source_aligns_in_corners()
    {
        // 來源 800×600 放在 1920×1080 讀稿機
        var tl = OutputLayout.Compute(ScaleMode.Original, OutputAlign.TopLeft, false, false, 800, 600, 1920, 1080);
        Assert.Equal((0f, 0f, 800f, 600f), tl);
        var br = OutputLayout.Compute(ScaleMode.Original, OutputAlign.BottomRight, false, false, 800, 600, 1920, 1080);
        Assert.Equal((1120f, 480f, 800f, 600f), br);
    }

    [Fact]
    public void Original_larger_source_is_cropped_with_negative_offset()
    {
        var c = OutputLayout.Compute(ScaleMode.Original, OutputAlign.Center, false, false, 2560, 1440, 1920, 1080);
        Assert.Equal((-320f, -180f, 2560f, 1440f), c);
    }

    [Fact]
    public void Horizontal_flip_mirrors_horizontal_alignment_on_screen()
    {
        // 使用者從玻璃看到「靠左」＝螢幕上靠右
        var left = OutputLayout.Compute(ScaleMode.Original, OutputAlign.Left, FlipMode.Horizontal, 800, 600, 1920, 1080);
        Assert.Equal(1120f, left.x);
        Assert.Equal(240f, left.y);   // 垂直不受水平翻轉影響
        var top = OutputLayout.Compute(ScaleMode.Original, OutputAlign.Top, FlipMode.Vertical, 800, 600, 1920, 1080);
        Assert.Equal(480f, top.y);    // 垂直翻轉：靠上＝螢幕上靠下
    }

    [Fact]
    public void Settings_defaults()
    {
        var s = new AppSettings();
        Assert.Equal(ScaleMode.Fit, s.Scale);
        Assert.Equal(OutputAlign.Center, s.Align);
        Assert.False(s.StartMinimized);
    }
}

/// <summary>用 HKCU\Software\LaptopMirroringTests\... 測試，不碰真的 Run 機碼。</summary>
public sealed class AutoStartTests : IDisposable
{
    private readonly string _root = $@"Software\LaptopMirroringTests\{Guid.NewGuid():N}";
    private readonly AutoStartManager _m;
    private string Run => _root + @"\Run";
    private string Approved => _root + @"\Approved";

    public AutoStartTests() => _m = new AutoStartManager(Run, Approved);

    public void Dispose()
    {
        Registry.CurrentUser.DeleteSubKeyTree(_root, throwOnMissingSubKey: false);
        using var parent = Registry.CurrentUser.OpenSubKey(@"Software\LaptopMirroringTests", writable: true);
        if (parent != null && parent.SubKeyCount == 0) Registry.CurrentUser.DeleteSubKey(@"Software\LaptopMirroringTests", false);
    }

    [Fact]
    public void Command_quotes_path_and_adds_tray()
    {
        Assert.Equal(@"""C:\A B\x.exe""", AutoStartManager.BuildCommand(@"C:\A B\x.exe", false));
        Assert.Equal(@"""C:\A B\x.exe"" --tray", AutoStartManager.BuildCommand(@"C:\A B\x.exe", true));
    }

    [Fact]
    public void Enable_disable_roundtrip()
    {
        Assert.False(_m.IsEnabled());
        _m.Enable(@"C:\x.exe", startMinimized: true);
        Assert.True(_m.IsEnabled());
        Assert.Equal(@"""C:\x.exe"" --tray", _m.ReadCommand());
        _m.Disable();
        Assert.False(_m.IsEnabled());
        Assert.Null(_m.ReadCommand());
    }

    [Fact]
    public void Disabled_in_task_manager_counts_as_off_and_enable_clears_it()
    {
        _m.Enable(@"C:\x.exe", false);
        using (var a = Registry.CurrentUser.CreateSubKey(Approved))
            a.SetValue(AutoStartManager.ValueName, new byte[] { 3, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0 }, RegistryValueKind.Binary);
        Assert.False(_m.IsEnabled());
        _m.Enable(@"C:\x.exe", false);
        Assert.True(_m.IsEnabled());
    }

    [Fact]
    public void Approved_even_byte_means_enabled()
    {
        _m.Enable(@"C:\x.exe", false);
        using (var a = Registry.CurrentUser.CreateSubKey(Approved))
            a.SetValue(AutoStartManager.ValueName, new byte[] { 2, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0 }, RegistryValueKind.Binary);
        Assert.True(_m.IsEnabled());
    }

    [Fact]
    public void Repair_fixes_moved_exe_and_tray_flag_only_when_enabled()
    {
        Assert.False(_m.Repair(@"C:\new\x.exe", false));   // 沒啟用就不寫
        Assert.Null(_m.ReadCommand());
        _m.Enable(@"C:\old\x.exe", false);
        Assert.True(_m.Repair(@"C:\new\x.exe", true));
        Assert.Equal(@"""C:\new\x.exe"" --tray", _m.ReadCommand());
        Assert.False(_m.Repair(@"C:\new\x.exe", true));    // 已一致
    }
}
