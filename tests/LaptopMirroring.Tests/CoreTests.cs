using LaptopMirroring.Core.Capture;
using LaptopMirroring.Core.Displays;
using LaptopMirroring.Core.Hotkeys;
using LaptopMirroring.Core.Presentation;
using LaptopMirroring.Core.Rendering;
using LaptopMirroring.Core.Settings;
using Xunit;

namespace LaptopMirroring.Tests;

internal static class Fake
{
    public static DisplayInfo Display(int n, bool primary = false, bool internalPanel = false, string name = "", string path = "",
        ushort mfg = 0, ushort product = 0, int w = 1920, int h = 1080, int left = 0) => new()
    {
        GdiName = $@"\\.\DISPLAY{n}",
        Bounds = new PixelRect(left, 0, w, h),
        IsPrimary = primary,
        IsInternal = internalPanel,
        FriendlyName = name,
        DevicePath = path,
        EdidManufacturerId = mfg,
        EdidProductCodeId = product,
    };
}

public class DisplayIdentityTests
{
    [Fact]
    public void Matches_by_device_path_even_if_gdi_number_changed()
    {
        var saved = Fake.Display(2, name: "ELO", path: @"\\?\DISPLAY#ELO1#abc", mfg: 1, product: 2).Identity;
        // 換插孔後 GDI 編號變成 3，但 DevicePath 相同
        var now = new[] { Fake.Display(1, primary: true), Fake.Display(3, name: "ELO", path: @"\\?\DISPLAY#ELO1#abc", mfg: 1, product: 2) };
        Assert.Equal(@"\\.\DISPLAY3", saved.FindIn(now)!.GdiName);
    }

    [Fact]
    public void Falls_back_to_edid_when_path_differs()
    {
        var saved = Fake.Display(2, name: "ELO", path: "old-path", mfg: 0x1234, product: 0x10).Identity;
        var now = new[] { Fake.Display(1, primary: true, mfg: 9, product: 9), Fake.Display(2, name: "ELO", path: "new-path", mfg: 0x1234, product: 0x10) };
        Assert.Equal(@"\\.\DISPLAY2", saved.FindIn(now)!.GdiName);
    }

    [Fact]
    public void Two_identical_models_are_disambiguated_by_gdi_name()
    {
        var saved = Fake.Display(2, name: "BenQ", path: "p2-old", mfg: 5, product: 6).Identity;
        var now = new[] { Fake.Display(1, name: "BenQ", path: "p1", mfg: 5, product: 6), Fake.Display(2, name: "BenQ", path: "p2", mfg: 5, product: 6) };
        Assert.Equal(@"\\.\DISPLAY2", saved.FindIn(now)!.GdiName);
    }

    [Fact]
    public void Returns_null_when_display_is_gone()
    {
        var saved = Fake.Display(2, path: "p2", mfg: 1, product: 2).Identity;
        Assert.Null(saved.FindIn([Fake.Display(1, primary: true, path: "p1", mfg: 3, product: 4)]));
    }
}

public class DisplaySelectorTests
{
    [Fact]
    public void First_run_picks_primary_as_source_and_external_as_output()
    {
        var displays = new[] { Fake.Display(1, primary: true, internalPanel: true), Fake.Display(2, name: "ELO") };
        var (src, outp) = DisplaySelector.Choose(displays, null, null);
        Assert.Equal(1, src!.Number);
        Assert.Equal(2, outp!.Number);
    }

    [Fact]
    public void Output_list_excludes_source()
    {
        var displays = new[] { Fake.Display(1, primary: true), Fake.Display(2), Fake.Display(3) };
        var list = DisplaySelector.OutputCandidates(displays, displays[1]);
        Assert.DoesNotContain(list, d => d.Number == 2);
        Assert.Equal(2, list.Count);
    }

    [Fact]
    public void Saved_output_is_restored()
    {
        var displays = new[] { Fake.Display(1, primary: true, path: "a"), Fake.Display(2, path: "b"), Fake.Display(3, path: "c") };
        var (_, outp) = DisplaySelector.Choose(displays, null, displays[2].Identity);
        Assert.Equal(3, outp!.Number);
    }

    [Fact]
    public void Saved_output_equal_to_source_is_ignored()
    {
        var displays = new[] { Fake.Display(1, primary: true, path: "a"), Fake.Display(2, path: "b") };
        var (src, outp) = DisplaySelector.Choose(displays, displays[0].Identity, displays[0].Identity);
        Assert.Equal(1, src!.Number);
        Assert.Equal(2, outp!.Number);
    }

    [Fact]
    public void Single_display_has_no_teleprompter_candidate()
    {
        var one = new[] { Fake.Display(1, primary: true) };
        Assert.False(DisplaySelector.HasTeleprompterCandidate(one));
        var (_, outp) = DisplaySelector.Choose(one, null, null);
        Assert.Null(outp);
    }

    [Fact]
    public void Label_uses_builtin_name_for_internal_panel_and_fallback_for_unknown()
    {
        Assert.Equal("顯示器 1 · 內建螢幕 · 1920×1080", DisplaySelector.Label(Fake.Display(1, internalPanel: true, name: "XYZ")));
        Assert.Equal("顯示器 2 · 外接顯示器 · 1280×720", DisplaySelector.Label(Fake.Display(2, w: 1280, h: 720)));
        Assert.Equal("顯示器 2 · ELO · 1280×720", DisplaySelector.Label(Fake.Display(2, name: "ELO", w: 1280, h: 720)));
    }
}

public class HotkeyGestureTests
{
    [Fact]
    public void Default_is_ctrl_alt_shift_m()
    {
        Assert.Equal("Ctrl + Alt + Shift + M", HotkeyGesture.Default.ToString());
        Assert.Equal("Ctrl+Alt+Shift+M", HotkeyGesture.Default.ToCompactString());
        Assert.True(HotkeyGesture.Default.IsValid);
    }

    [Theory]
    [InlineData(HotkeyModifiers.Shift, 0x4Du, false)]          // 只有 Shift 不行
    [InlineData(HotkeyModifiers.None, 0x70u, false)]           // 沒有修飾鍵
    [InlineData(HotkeyModifiers.Control, 0x11u, false)]        // 主鍵是修飾鍵
    [InlineData(HotkeyModifiers.Win | HotkeyModifiers.Shift, 0x4Du, true)]
    [InlineData(HotkeyModifiers.Alt, 0x70u, true)]
    public void Validation(HotkeyModifiers mods, uint vk, bool valid) =>
        Assert.Equal(valid, new HotkeyGesture(mods, vk).IsValid);

    [Fact]
    public void Key_names_for_function_and_digit_keys()
    {
        Assert.Equal("F12", HotkeyGesture.KeyName(0x7B));
        Assert.Equal("5", HotkeyGesture.KeyName(0x35));
        Assert.Equal(["Ctrl", "Win", "F1"], new HotkeyGesture(HotkeyModifiers.Control | HotkeyModifiers.Win, 0x70).Keys);
    }
}

public class SettingsStoreTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "lm-tests-" + Guid.NewGuid().ToString("N"));
    private string FilePath => Path.Combine(_dir, "settings.json");

    [Fact]
    public void Missing_file_gives_defaults()
    {
        var s = new SettingsStore(FilePath).Load();
        Assert.Equal(FlipMode.Horizontal, s.Flip);
        Assert.Equal(HotkeyGesture.Default, s.Hotkey);
        Assert.True(s.ConfineCursor);
    }

    [Fact]
    public void Roundtrip_preserves_values_and_identity()
    {
        var store = new SettingsStore(FilePath);
        var id = Fake.Display(2, name: "ELO 15\"", path: @"\\?\DISPLAY#ELO", mfg: 0x1234, product: 0x5678).Identity;
        store.Save(new AppSettings
        {
            Flip = FlipMode.Both,
            Hotkey = new HotkeyGesture(HotkeyModifiers.Control | HotkeyModifiers.Alt, 0x7B),
            Output = id,
            FirstRunTipDismissed = true,
        });
        var s = store.Load();
        Assert.Equal(FlipMode.Both, s.Flip);
        Assert.Equal("Ctrl + Alt + F12", s.Hotkey.ToString());
        Assert.Equal(id, s.Output);
        Assert.True(s.FirstRunTipDismissed);
    }

    [Fact]
    public void Corrupt_file_falls_back_to_defaults_and_keeps_backup()
    {
        Directory.CreateDirectory(_dir);
        File.WriteAllText(FilePath, "{ not json");
        var s = new SettingsStore(FilePath).Load();
        Assert.Equal(FlipMode.Horizontal, s.Flip);
        Assert.True(File.Exists(FilePath + ".bad"));
    }

    [Fact]
    public void Invalid_hotkey_in_file_is_replaced_by_default()
    {
        Directory.CreateDirectory(_dir);
        File.WriteAllText(FilePath, """{ "Hotkey": { "Modifiers": "Shift", "VirtualKey": 77 } }""");
        Assert.Equal(HotkeyGesture.Default, new SettingsStore(FilePath).Load().Hotkey);
    }

    public void Dispose() { try { Directory.Delete(_dir, true); } catch { } }
}

public class StatusPresenterTests
{
    [Fact]
    public void Ready_mentions_output_and_flip_verb()
    {
        var v = StatusPresenter.Compute(AppState.Ready, "顯示器 2", FlipMode.Horizontal, ErrorCode.None);
        Assert.Equal("準備就緒", v.Title);
        Assert.Equal("按「開始鏡像」，畫面會左右翻轉後送到顯示器 2。", v.Message);
        Assert.Equal(StatusTone.Neutral, v.Tone);
    }

    [Fact]
    public void Mirroring_does_not_show_fps()
    {
        Assert.Equal("水平翻轉 → 顯示器 2", StatusPresenter.Compute(AppState.Mirroring, "顯示器 2", FlipMode.Horizontal, ErrorCode.None).Message);
        Assert.Equal("垂直翻轉 → 顯示器 2", StatusPresenter.Compute(AppState.Mirroring, "顯示器 2", FlipMode.Vertical, ErrorCode.None).Message);
    }

    [Theory]
    [InlineData(ErrorCode.OutputLost, "讀稿機螢幕已中斷連線")]
    [InlineData(ErrorCode.Capture, "無法擷取畫面")]
    [InlineData(ErrorCode.Unknown, "無法開始鏡像")]
    public void Error_titles(ErrorCode code, string title)
    {
        var v = StatusPresenter.Compute(AppState.Error, "顯示器 2", FlipMode.Horizontal, code);
        Assert.Equal(title, v.Title);
        Assert.Equal(StatusTone.Error, v.Tone);
    }

    [Fact]
    public void No_teleprompter_is_warning()
    {
        var v = StatusPresenter.Compute(AppState.NoTeleprompter, "", FlipMode.Horizontal, ErrorCode.None);
        Assert.Equal(StatusTone.Warning, v.Tone);
        Assert.Contains("Win + P", v.Message);
    }

    [Fact]
    public void Tray_tooltip()
    {
        Assert.Equal("讀稿機鏡像 — 鏡像中（顯示器 2）", StatusPresenter.TrayTooltip(AppState.Mirroring, "顯示器 2"));
        Assert.Equal("讀稿機鏡像 · 鏡像中", StatusPresenter.TrayHeader(AppState.Mirroring));
    }
}

public class FlipMathTests
{
    [Fact]
    public void Horizontal_swaps_u_only() =>
        Assert.Equal(new System.Numerics.Vector4(1, 0, 0, 1), FlipMath.Uv(FlipMode.Horizontal, 0, 0, 1, 1));

    [Fact]
    public void Vertical_swaps_v_only() =>
        Assert.Equal(new System.Numerics.Vector4(0, 1, 1, 0), FlipMath.Uv(FlipMode.Vertical, 0, 0, 1, 1));

    [Fact]
    public void Cursor_at_left_edge_appears_at_right_edge()
    {
        var r = FlipMath.CursorNdc(FlipMode.Horizontal, 1000, 500, 0, 0, 100, 50);
        Assert.Equal(0.8f, r.X, 4);
        Assert.Equal(1f, r.Z, 4);
    }

    [Fact]
    public void Fit_pillarboxes_narrower_source()
    {
        var (x, y, w, h) = FlipMath.Fit(1000, 1000, 1920, 1080);
        Assert.Equal(1080, w, 3); Assert.Equal(1080, h, 3);
        Assert.Equal(420, x, 3); Assert.Equal(0, y, 3);
    }
}

public class CursorShapeConverterTests
{
    [Fact]
    public void Monochrome_and_xor_masks()
    {
        byte and = 0b1001_1111, xor = 0b0011_0000;
        var s = CursorShapeConverter.Convert(CursorShapeConverter.Monochrome, 8, 2, 1, 0, 0, [and, xor]);
        Assert.Equal(1, s.Height);
        Assert.Equal(0, s.Bgra[3]);
        Assert.Equal(new byte[] { 0, 0, 0, 255 }, s.Bgra[4..8]);
        Assert.Equal(new byte[] { 255, 255, 255, 255 }, s.Bgra[8..12]);
    }

    [Fact]
    public void Masked_color_alpha_zero_becomes_opaque()
    {
        var s = CursorShapeConverter.Convert(CursorShapeConverter.MaskedColor, 1, 1, 4, 0, 0, [10, 20, 30, 0]);
        Assert.Equal(new byte[] { 10, 20, 30, 255 }, s.Bgra);
    }
}
