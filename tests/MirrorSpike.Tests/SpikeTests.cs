using MirrorSpike;
using Vortice.DXGI;
using Xunit;

public class FlipMathTests
{
    [Fact]
    public void Horizontal_swaps_u_only()
    {
        var uv = FlipMath.Uv(FlipMode.Horizontal, 0, 0, 1, 1);
        Assert.Equal(new System.Numerics.Vector4(1, 0, 0, 1), uv);
    }

    [Fact]
    public void Both_swaps_u_and_v()
    {
        var uv = FlipMath.Uv(FlipMode.Both, 0, 0, 1, 1);
        Assert.Equal(new System.Numerics.Vector4(1, 1, 0, 0), uv);
    }

    [Fact]
    public void Cursor_at_left_edge_appears_at_right_edge_when_horizontal()
    {
        // 1000x500 畫面，游標 (0,0) 大小 100x50 → 翻轉後應在最右邊、仍在最上面
        var r = FlipMath.CursorNdc(FlipMode.Horizontal, 1000, 500, 0, 0, 100, 50);
        Assert.Equal(0.8f, r.X, 4);   // x0 = 0.9*2-1
        Assert.Equal(1f, r.Z, 4);     // x1
        Assert.Equal(1f, r.Y, 4);     // y0 頂端
        Assert.Equal(0.8f, r.W, 4);   // y1
    }

    [Fact]
    public void Fit_letterboxes_wider_source()
    {
        var (x, y, w, h) = FlipMath.Fit(1920, 1080, 1024, 768);
        Assert.Equal(0, x, 3);
        Assert.Equal(1024, w, 3);
        Assert.Equal(576, h, 3);
        Assert.Equal(96, y, 3);
    }
}

public class CursorShapeTests
{
    [Fact]
    public void Monochrome_maps_and_xor_to_transparent_black_white()
    {
        // 8x1 游標：pitch 1，高度 2（AND 列 + XOR 列）
        // 像素0: AND1 XOR0 透明；像素1: AND0 XOR0 黑；像素2: AND0 XOR1 白；像素3: AND1 XOR1 反相→黑
        byte and = 0b1001_1111, xor = 0b0011_0000;
        var si = new OutduplPointerShapeInfo { Type = 1, Width = 8, Height = 2, Pitch = 1 };
        var s = DuplicationCapture.ConvertShape(si, [and, xor]);
        Assert.Equal(8, s.Width); Assert.Equal(1, s.Height);
        Assert.Equal(0, s.Bgra[3]);                       // 透明
        Assert.Equal(new byte[] { 0, 0, 0, 255 }, s.Bgra[4..8]);
        Assert.Equal(new byte[] { 255, 255, 255, 255 }, s.Bgra[8..12]);
        Assert.Equal(new byte[] { 0, 0, 0, 255 }, s.Bgra[12..16]);
    }

    [Fact]
    public void Color_cursor_passes_through()
    {
        var si = new OutduplPointerShapeInfo { Type = 2, Width = 1, Height = 1, Pitch = 4 };
        var s = DuplicationCapture.ConvertShape(si, [10, 20, 30, 128]);
        Assert.Equal(new byte[] { 10, 20, 30, 128 }, s.Bgra);
    }
}

public class OptionsTests
{
    [Fact]
    public void Parses_numeric_display_and_flip()
    {
        var o = Options.Parse(["--target", "2", "--flip", "hv", "--windowed"]);
        Assert.Equal(@"\.\DISPLAY2", o.TargetDevice);
        Assert.Equal(FlipMode.Both, o.Flip);
        Assert.True(o.ForceWindowed);
    }

    [Fact]
    public void Unknown_argument_throws() =>
        Assert.Throws<ArgumentException>(() => Options.Parse(["--bogus"]));
}
