using System.Numerics;
using System.Runtime.InteropServices;
using Vortice.D3DCompiler;
using Vortice.Direct3D;
using Vortice.Direct3D11;
using Vortice.DXGI;
using Vortice.Mathematics;
using LaptopMirroring.Core.Capture;

namespace LaptopMirroring.Core.Rendering;

/// <summary>
/// 預先編譯好的著色器（DXBC，跟 CPU 架構無關）。E3.1：執行時不再依賴系統的 d3dcompiler_47.dll，
/// x64 / ARM64 都一樣；只有嵌入的位元碼遺失時才退回執行時編譯。位元碼由單元測試比對、必要時重新產生。
/// </summary>
internal static class ShaderBytecode
{
    public static string ResourceName(string entry) => $"LaptopMirroring.Core.Rendering.Shaders.{entry}.cso";

    public static byte[] Load(string entry, string profile)
    {
        using var s = typeof(ShaderBytecode).Assembly.GetManifestResourceStream(ResourceName(entry));
        if (s != null)
        {
            var buf = new byte[s.Length];
            s.ReadExactly(buf);
            return buf;
        }
        Diagnostics.AppLog.Info($"找不到預編譯著色器 {entry}，改用執行時編譯");
        return Compile(entry, profile);
    }

    public static byte[] Compile(string entry, string profile) =>
        Compiler.Compile(MirrorRenderer.Hlsl, entry, "mirror.hlsl", profile).ToArray();
}

/// <summary>把擷取畫面以翻轉後的貼圖座標畫到輸出視窗的 swap chain 上（全程 GPU）。</summary>
public sealed class MirrorRenderer : IDisposable
{
    internal const string Hlsl = @"
cbuffer Quad : register(b0)
{
    float4 dstRect; // NDC: x0, y0, x1, y1
    float4 uvRect;  // u0, v0, u1, v1 (flip = swap)
};
Texture2D tex : register(t0);
SamplerState smp : register(s0);
struct VSOut { float4 pos : SV_Position; float2 uv : TEXCOORD0; };
VSOut VSMain(uint id : SV_VertexID)
{
    float2 t = float2(id & 1, id >> 1);
    VSOut o;
    o.pos = float4(lerp(dstRect.x, dstRect.z, t.x), lerp(dstRect.y, dstRect.w, t.y), 0, 1);
    o.uv  = float2(lerp(uvRect.x, uvRect.z, t.x), lerp(uvRect.y, uvRect.w, t.y));
    return o;
}
float4 PSMain(VSOut i) : SV_Target { return tex.Sample(smp, i.uv); }
";

    [StructLayout(LayoutKind.Sequential)]
    private struct QuadCb { public Vector4 Dst; public Vector4 Uv; }

    private readonly ID3D11Device _device;
    private readonly ID3D11DeviceContext _ctx;
    private readonly IDXGISwapChain1 _swapChain;
    private ID3D11RenderTargetView? _rtv;
    private readonly ID3D11VertexShader _vs;
    private readonly ID3D11PixelShader _ps;
    private readonly ID3D11Buffer _cb;
    private readonly ID3D11SamplerState _sampler;
    private readonly ID3D11BlendState _alphaBlend;
    private ID3D11Texture2D? _cursorTex;
    private ID3D11ShaderResourceView? _cursorSrv;
    private int _cursorVersion = -1;
    private int _bbWidth, _bbHeight;

    public FlipMode Flip { get; set; }

    public MirrorRenderer(ICaptureSource cap, IntPtr hwnd, int width, int height, FlipMode flip)
    {
        _device = cap.Device;
        _ctx = cap.Context;
        Flip = flip;

        var scd = new SwapChainDescription1
        {
            Width = (uint)Math.Max(1, width),
            Height = (uint)Math.Max(1, height),
            Format = Format.B8G8R8A8_UNorm,
            BufferCount = 2,
            BufferUsage = Usage.RenderTargetOutput,
            SampleDescription = new SampleDescription(1, 0),
            SwapEffect = SwapEffect.FlipDiscard,
            Scaling = Scaling.Stretch,
            AlphaMode = AlphaMode.Ignore,
        };
        _swapChain = cap.Factory.CreateSwapChainForHwnd(_device, hwnd, scd);
        cap.Factory.MakeWindowAssociation(hwnd, WindowAssociationFlags.IgnoreAll);
        _bbWidth = (int)scd.Width; _bbHeight = (int)scd.Height;
        CreateRtv();

        _vs = _device.CreateVertexShader(ShaderBytecode.Load("VSMain", "vs_5_0"));
        _ps = _device.CreatePixelShader(ShaderBytecode.Load("PSMain", "ps_5_0"));
        _cb = _device.CreateBuffer(new BufferDescription((uint)Marshal.SizeOf<QuadCb>(), BindFlags.ConstantBuffer, ResourceUsage.Default));
        _sampler = _device.CreateSamplerState(SamplerDescription.LinearClamp);
        _alphaBlend = _device.CreateBlendState(BlendDescription.NonPremultiplied);

        using var dxgiDevice = _device.QueryInterface<IDXGIDevice1>();
        dxgiDevice.MaximumFrameLatency = 1;
    }

    private void CreateRtv()
    {
        using var bb = _swapChain.GetBuffer<ID3D11Texture2D>(0);
        _rtv = _device.CreateRenderTargetView(bb);
    }

    /// <summary>畫一張全黑畫面（啟動時先讓讀稿機螢幕變黑）。</summary>
    public void Clear()
    {
        if (_rtv == null) return;
        _ctx.OMSetRenderTargets(_rtv);
        _ctx.ClearRenderTargetView(_rtv, new Color4(0, 0, 0, 1));
    }

    /// <summary>R9 縮放方式與對齊（鏡像中可即時切換）。</summary>
    public ScaleMode Scale { get; set; } = ScaleMode.Fit;
    public OutputAlign Align { get; set; } = OutputAlign.Center;

    public void Render(ICaptureSource cap)
    {
        if (cap.CurrentFrame == null || _rtv == null) return;
        var flip = Flip;
        float srcW = cap.Width, srcH = cap.Height;
        var (vx, vy, vw, vh) = OutputLayout.Compute(Scale, Align, flip, srcW, srcH, _bbWidth, _bbHeight);

        _ctx.OMSetRenderTargets(_rtv);
        _ctx.ClearRenderTargetView(_rtv, new Color4(0, 0, 0, 1));
        _ctx.RSSetViewport(new Viewport(vx, vy, vw, vh));
        _ctx.IASetPrimitiveTopology(PrimitiveTopology.TriangleStrip);
        _ctx.VSSetShader(_vs);
        _ctx.PSSetShader(_ps);
        _ctx.VSSetConstantBuffer(0, _cb);
        _ctx.PSSetSampler(0, _sampler);

        var q = new QuadCb { Dst = new Vector4(-1, 1, 1, -1), Uv = FlipMath.Uv(flip, 0, 0, 1, 1) };
        _ctx.UpdateSubresource(in q, _cb);
        _ctx.OMSetBlendState(null);
        _ctx.PSSetShaderResource(0, cap.CurrentFrame);
        _ctx.Draw(4, 0);

        var cur = cap.Cursor;
        if (cur.Visible && cur.Shape != null)
        {
            UpdateCursorTexture(cur);
            q = new QuadCb
            {
                Dst = FlipMath.CursorNdc(flip, srcW, srcH, cur.X, cur.Y, cur.Shape.Width, cur.Shape.Height),
                Uv = FlipMath.Uv(flip, 0, 0, 1, 1)
            };
            _ctx.UpdateSubresource(in q, _cb);
            _ctx.OMSetBlendState(_alphaBlend);
            _ctx.PSSetShaderResource(0, _cursorSrv!);
            _ctx.Draw(4, 0);
        }
    }

    /// <summary>送出畫面；裝置遺失時丟出 CaptureUnavailableException。</summary>
    public void Present(int syncInterval)
    {
        var r = _swapChain.Present((uint)syncInterval, PresentFlags.None);
        if (r.Code is Native.Win32.DXGI_ERROR_DEVICE_REMOVED or Native.Win32.DXGI_ERROR_DEVICE_RESET)
            throw new CaptureUnavailableException("顯示卡裝置遺失", r.Code);
    }

    // PresentCount → 該張畫面的擷取時間（QPC），用來量「擷取 → 讀稿機螢幕 vblank」的上屏延遲
    private readonly Dictionary<uint, long> _pending = new();
    private uint _lastMeasured;

    public void TrackPresent(long frameQpc)
    {
        if (frameQpc <= 0) return;
        uint pc = _swapChain.LastPresentCount;
        _pending[pc] = frameQpc;
        if (_pending.Count > 64)
            foreach (var k in _pending.Keys.Where(k => k + 32 < pc).ToList()) _pending.Remove(k);
    }

    /// <summary>最近一張已上屏畫面的延遲（毫秒）；沒有新資料回傳 null。</summary>
    public double? PollDisplayLatency()
    {
        if (_swapChain.GetFrameStatistics(out FrameStatistics fs).Failure) return null;
        if (fs.PresentCount == _lastMeasured) return null;
        _lastMeasured = fs.PresentCount;
        if (!_pending.Remove(fs.PresentCount, out long qpc)) return null;
        double ms = (fs.SyncQPCTime - qpc) * 1000.0 / System.Diagnostics.Stopwatch.Frequency;
        return ms is > 0 and < 1000 ? ms : null;
    }

    private void UpdateCursorTexture(CursorState cur)
    {
        if (_cursorVersion == cur.ShapeVersion && _cursorTex != null) return;
        var c = cur.Shape!;
        _cursorSrv?.Dispose(); _cursorTex?.Dispose();
        var desc = new Texture2DDescription(Format.B8G8R8A8_UNorm, (uint)c.Width, (uint)c.Height, arraySize: 1, mipLevels: 1,
            bindFlags: BindFlags.ShaderResource, usage: ResourceUsage.Default);
        _cursorTex = _device.CreateTexture2D(desc);
        _ctx.UpdateSubresource(c.Bgra, _cursorTex, 0, (uint)(c.Width * 4), 0, null);
        _cursorSrv = _device.CreateShaderResourceView(_cursorTex);
        _cursorVersion = cur.ShapeVersion;
    }

    public void Dispose()
    {
        _cursorSrv?.Dispose(); _cursorTex?.Dispose();
        _alphaBlend.Dispose(); _sampler.Dispose(); _cb.Dispose();
        _ps.Dispose(); _vs.Dispose();
        _ctx.OMSetRenderTargets((ID3D11RenderTargetView)null!);
        _rtv?.Dispose(); _swapChain.Dispose();
    }
}
