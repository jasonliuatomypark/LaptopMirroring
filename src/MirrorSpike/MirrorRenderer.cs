using System.Numerics;
using System.Runtime.InteropServices;
using Vortice.D3DCompiler;
using Vortice.Direct3D;
using Vortice.Direct3D11;
using Vortice.DXGI;
using Vortice.Mathematics;

namespace MirrorSpike;

/// <summary>
/// 把桌面貼圖以翻轉後的貼圖座標畫到輸出視窗的 swap chain 上（全程 GPU）。
/// 翻轉只是把 UV 的 u（或 v）對調，不需要額外複製或運算成本。
/// </summary>
public sealed class MirrorRenderer : IDisposable
{
    private const string Hlsl = @"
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
    float2 t = float2(id & 1, id >> 1); // (0,0) (1,0) (0,1) (1,1) triangle strip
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
    private readonly FlipMode _flip;
    private bool _resizedFlag;

    /// <summary>上一次 Resize() 是否真的改變了尺寸（讀取後清除）。</summary>
    public bool ConsumeResizeFlag() { bool f = _resizedFlag; _resizedFlag = false; return f; }

    private readonly SwapChainFlags _scFlags;
    /// <summary>--waitable 時的 frame latency waitable object；否則為 Zero。</summary>
    public IntPtr WaitHandle { get; }

    public MirrorRenderer(DuplicationCapture cap, IntPtr hwnd, int width, int height, FlipMode flip, bool waitable = false)
    {
        _scFlags = waitable ? SwapChainFlags.FrameLatencyWaitableObject : SwapChainFlags.None;
        _device = cap.Device;
        _ctx = cap.Context;
        _flip = flip;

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
            Flags = _scFlags,
        };
        _swapChain = cap.Factory.CreateSwapChainForHwnd(_device, hwnd, scd);
        cap.Factory.MakeWindowAssociation(hwnd, WindowAssociationFlags.IgnoreAltEnter);
        _bbWidth = (int)scd.Width; _bbHeight = (int)scd.Height;
        CreateRtv();

        var vsCode = Compiler.Compile(Hlsl, "VSMain", "mirror.hlsl", "vs_5_0");
        var psCode = Compiler.Compile(Hlsl, "PSMain", "mirror.hlsl", "ps_5_0");
        _vs = _device.CreateVertexShader(vsCode.Span);
        _ps = _device.CreatePixelShader(psCode.Span);
        _cb = _device.CreateBuffer(new BufferDescription((uint)Marshal.SizeOf<QuadCb>(), BindFlags.ConstantBuffer, ResourceUsage.Default));
        _sampler = _device.CreateSamplerState(SamplerDescription.LinearClamp);
        _alphaBlend = _device.CreateBlendState(BlendDescription.NonPremultiplied);

        // 降低 GPU 佇列深度（預設 3 張）以減少延遲
        using var dxgiDevice = _device.QueryInterface<IDXGIDevice1>();
        dxgiDevice.MaximumFrameLatency = 1;
        if (waitable)
        {
            using var sc2 = _swapChain.QueryInterface<IDXGISwapChain2>();
            sc2.MaximumFrameLatency = 1;
            WaitHandle = sc2.FrameLatencyWaitableObject;
        }
        _media = _swapChain.QueryInterfaceOrNull<IDXGISwapChainMedia>();
    }

    private void CreateRtv()
    {
        using var bb = _swapChain.GetBuffer<ID3D11Texture2D>(0);
        _rtv = _device.CreateRenderTargetView(bb);
    }

    public void Resize(int width, int height)
    {
        width = Math.Max(1, width); height = Math.Max(1, height);
        if (width == _bbWidth && height == _bbHeight) return;
        _ctx.OMSetRenderTargets((ID3D11RenderTargetView)null!);
        _rtv?.Dispose(); _rtv = null;
        _ctx.Flush();
        _swapChain.ResizeBuffers(2, (uint)width, (uint)height, Format.B8G8R8A8_UNorm, _scFlags).CheckError();
        _bbWidth = width; _bbHeight = height;
        CreateRtv();
        _resizedFlag = true;
        Log.Info($"swap chain resized {width}x{height}");
    }

    public void Render(DuplicationCapture cap)
    {
        if (cap.DesktopSrv == null || _rtv == null) return;

        // 等比縮放置中（R9 的最小版本）
        float srcW = cap.Width, srcH = cap.Height;
        var (vx, vy, vw, vh) = FlipMath.Fit(srcW, srcH, _bbWidth, _bbHeight);

        _ctx.OMSetRenderTargets(_rtv);
        _ctx.ClearRenderTargetView(_rtv, new Color4(0, 0, 0, 1));
        _ctx.RSSetViewport(new Viewport(vx, vy, vw, vh));
        _ctx.IASetPrimitiveTopology(PrimitiveTopology.TriangleStrip);
        _ctx.VSSetShader(_vs);
        _ctx.PSSetShader(_ps);
        _ctx.VSSetConstantBuffer(0, _cb);
        _ctx.PSSetSampler(0, _sampler);

        // 1) 桌面：整張畫面，UV 翻轉
        var q = new QuadCb { Dst = new Vector4(-1, 1, 1, -1), Uv = FlipMath.Uv(_flip, 0, 0, 1, 1) };
        _ctx.UpdateSubresource(in q, _cb);
        _ctx.OMSetBlendState(null);
        _ctx.PSSetShaderResource(0, cap.DesktopSrv);
        _ctx.Draw(4, 0);

        // 2) 游標：先算出在「原始」畫面上的位置，再把位置與圖案一起翻轉
        if (cap.CursorVisible && cap.Cursor != null)
        {
            UpdateCursorTexture(cap);
            var c = cap.Cursor;
            q = new QuadCb
            {
                Dst = FlipMath.CursorNdc(_flip, srcW, srcH, cap.CursorX, cap.CursorY, c.Width, c.Height),
                Uv = FlipMath.Uv(_flip, 0, 0, 1, 1)
            };
            _ctx.UpdateSubresource(in q, _cb);
            _ctx.OMSetBlendState(_alphaBlend);
            _ctx.PSSetShaderResource(0, _cursorSrv!);
            _ctx.Draw(4, 0);
        }
    }

    public void Present(int syncInterval) => _swapChain.Present((uint)syncInterval, PresentFlags.None);

    private readonly IDXGISwapChainMedia? _media;

    /// <summary>
    /// 最近一次上屏的呈現方式：Composed（經 DWM 合成，通常多 1 幀）、Overlay（硬體 overlay / MPO）、
    /// None（independent flip，直接翻頁）、CompositionFailure。取不到時回傳 null。
    /// </summary>
    public FramePresentationMode? PresentationMode()
    {
        if (_media == null) return null;
        try
        {
            var st = _media.FrameStatisticsMedia;
            return st.CompositionMode;
        }
        catch { return null; }
    }

    // PresentCount -> 該張畫面在 DWM 端的呈現時間（QPC），用來換算「上屏延遲」
    private readonly Dictionary<uint, long> _pending = new();
    private uint _lastMeasuredPresent;

    /// <summary>記錄剛送出的這張 Present 對應的桌面時間戳。</summary>
    public void TrackPresent(long desktopQpc)
    {
        if (desktopQpc <= 0) return;
        uint pc = _swapChain.LastPresentCount;
        _pending[pc] = desktopQpc;
        if (_pending.Count > 64)
            foreach (var k in _pending.Keys.Where(k => k + 32 < pc).ToList()) _pending.Remove(k);
    }

    /// <summary>
    /// 用 GetFrameStatistics 取得「最近一張實際在 vblank 上屏」的 PresentCount 與 SyncQPCTime，
    /// 回傳 桌面畫面產生 → 輸出螢幕 vblank 的毫秒數；沒有新資料回傳 null。
    /// </summary>
    public double? PollDisplayLatency()
    {
        if (_swapChain.GetFrameStatistics(out FrameStatistics fs).Failure) return null;
        if (fs.PresentCount == _lastMeasuredPresent) return null;
        _lastMeasuredPresent = fs.PresentCount;
        if (!_pending.Remove(fs.PresentCount, out long qpc)) return null;
        double ms = (fs.SyncQPCTime - qpc) * 1000.0 / System.Diagnostics.Stopwatch.Frequency;
        return ms is > 0 and < 1000 ? ms : null;
    }

    private void UpdateCursorTexture(DuplicationCapture cap)
    {
        if (_cursorVersion == cap.CursorShapeVersion && _cursorTex != null) return;
        var c = cap.Cursor!;
        _cursorSrv?.Dispose(); _cursorTex?.Dispose();
        var desc = new Texture2DDescription(Format.B8G8R8A8_UNorm, (uint)c.Width, (uint)c.Height, arraySize: 1, mipLevels: 1,
            bindFlags: BindFlags.ShaderResource, usage: ResourceUsage.Default);
        _cursorTex = _device.CreateTexture2D(desc);
        _ctx.UpdateSubresource(c.Bgra, _cursorTex, 0, (uint)(c.Width * 4), 0, null);
        _cursorSrv = _device.CreateShaderResourceView(_cursorTex);
        _cursorVersion = cap.CursorShapeVersion;
    }

    public void Dispose()
    {
        _cursorSrv?.Dispose(); _cursorTex?.Dispose();
        _alphaBlend.Dispose(); _sampler.Dispose(); _cb.Dispose();
        _ps.Dispose(); _vs.Dispose();
        _rtv?.Dispose(); _media?.Dispose(); _swapChain.Dispose();
    }
}
