using LaptopMirroring.Core.Capture;
using Vortice.Direct3D11;
using Vortice.DXGI;
using Xunit;

namespace LaptopMirroring.Tests;

internal sealed class FakeSource(string backend) : ICaptureSource
{
    public string BackendName { get; } = backend;
    public string AdapterName => "fake";
    public ID3D11Device Device => throw new NotSupportedException();
    public ID3D11DeviceContext Context => throw new NotSupportedException();
    public IDXGIFactory2 Factory => throw new NotSupportedException();
    public int Width => 1920;
    public int Height => 1080;
    public ID3D11ShaderResourceView? CurrentFrame => null;
    public CursorState Cursor { get; } = new();
    public long LastFrameQpc => 0;
    public bool ProtectedContentMasked => false;
    public string Notes => "";
    public AcquireResult Acquire(uint timeoutMs) => AcquireResult.Timeout;
    public void Dispose() { }
}

public class CaptureFactoryTests
{
    private const int Unsupported = unchecked((int)0x887A0004);
    private const int InvalidArg = unchecked((int)0x80070057);

    private static CaptureSourceFactory Make(Func<ICaptureSource> dda, Func<ICaptureSource> wgc, bool wgcSupported = true, List<string>? calls = null) =>
        new(_ => { calls?.Add("dda"); return dda(); }, _ => { calls?.Add("wgc"); return wgc(); }, () => wgcSupported);

    [Fact]
    public void Auto_uses_dda_when_it_works()
    {
        var calls = new List<string>();
        var sel = Make(() => new FakeSource("DDA"), () => new FakeSource("WGC"), calls: calls).Create(new CaptureRequest(@"\.\DISPLAY1"));
        Assert.Equal("DDA", sel.Source.BackendName);
        Assert.Equal(["dda"], calls);
    }

    [Theory]
    [InlineData(Unsupported, "DXGI_ERROR_UNSUPPORTED")]   // 混合顯卡
    [InlineData(InvalidArg, "跨 GPU")]                    // 裝置與 output 不在同一張卡
    public void Auto_falls_back_to_wgc_and_records_reason(int hr, string expectedInReason)
    {
        var sel = Make(() => throw new CaptureUnavailableException("dda failed", hr), () => new FakeSource("WGC"))
            .Create(new CaptureRequest(@"\.\DISPLAY1"));
        Assert.Equal("WGC", sel.Source.BackendName);
        Assert.Contains("自動改用 Windows.Graphics.Capture", sel.Reason);
        Assert.Contains(expectedInReason, sel.Reason);
    }

    [Fact]
    public void Auto_throws_when_wgc_not_supported()
    {
        var ex = Assert.Throws<CaptureUnavailableException>(() =>
            Make(() => throw new CaptureUnavailableException("dda failed", Unsupported), () => new FakeSource("WGC"), wgcSupported: false)
                .Create(new CaptureRequest(@"\.\DISPLAY1")));
        Assert.Contains("不支援", ex.Message);
    }

    [Fact]
    public void Auto_throws_with_both_reasons_when_wgc_also_fails()
    {
        var ex = Assert.Throws<CaptureUnavailableException>(() =>
            Make(() => throw new CaptureUnavailableException("dda failed", Unsupported), () => throw new CaptureUnavailableException("wgc failed", 1))
                .Create(new CaptureRequest(@"\.\DISPLAY1")));
        Assert.Contains("Desktop Duplication 失敗", ex.Message);
        Assert.Contains("wgc failed", ex.Message);
    }

    [Fact]
    public void Forced_wgc_skips_dda()
    {
        var calls = new List<string>();
        var sel = Make(() => new FakeSource("DDA"), () => new FakeSource("WGC"), calls: calls)
            .Create(new CaptureRequest(@"\.\DISPLAY1", Preference: CapturePreference.Wgc));
        Assert.Equal("WGC", sel.Source.BackendName);
        Assert.Equal(["wgc"], calls);
        Assert.Contains("--capture wgc", sel.Reason);
    }

    [Fact]
    public void Forced_dda_does_not_fall_back()
    {
        Assert.Throws<CaptureUnavailableException>(() =>
            Make(() => throw new CaptureUnavailableException("dda failed", Unsupported), () => new FakeSource("WGC"))
                .Create(new CaptureRequest(@"\.\DISPLAY1", Preference: CapturePreference.Dda)));
    }

    [Theory]
    [InlineData("wgc", CapturePreference.Wgc)]
    [InlineData("DDA", CapturePreference.Dda)]
    [InlineData(null, CapturePreference.Auto)]
    [InlineData("xyz", CapturePreference.Auto)]
    public void Parse_preference(string? value, CapturePreference expected) =>
        Assert.Equal(expected, CaptureSourceFactory.ParsePreference(value));
}
