using SharpGen.Runtime;
using Vortice.Direct3D;
using Vortice.Direct3D11;
using Vortice.DXGI;
using LaptopMirroring.Core.Diagnostics;
using static LaptopMirroring.Core.Native.Win32;

namespace LaptopMirroring.Core.Capture;

/// <summary>
/// DXGI Desktop Duplication 擷取來源（E1 Spike 核心）。
/// 依照來源螢幕找到「擁有該 output 的 adapter」並在該 adapter 上建立 D3D11 裝置，失敗時逐一嘗試其他 adapter。
/// </summary>
public sealed class DuplicationCaptureSource : ICaptureSource
{
    public string BackendName => "Desktop Duplication";
    public string AdapterName { get; private set; } = "";
    public ID3D11Device Device { get; private set; } = null!;
    public ID3D11DeviceContext Context { get; private set; } = null!;
    public IDXGIFactory2 Factory { get; private set; } = null!;
    public int Width { get; private set; }
    public int Height { get; private set; }
    public ID3D11ShaderResourceView? CurrentFrame { get; private set; }
    public CursorState Cursor { get; } = new();
    public long LastFrameQpc { get; private set; }
    public bool ProtectedContentMasked { get; private set; }
    public string Notes => "";

    public string OutputName { get; }

    private ID3D11Texture2D? _desktop;
    private IDXGIOutput1 _output = null!;
    private IDXGIOutputDuplication? _dup;
    private byte[] _shapeBuffer = new byte[64 * 64 * 4];

    public DuplicationCaptureSource(string gdiDeviceName)
    {
        OutputName = gdiDeviceName;
        Initialize();
    }

    private void Initialize()
    {
        Factory = DXGI.CreateDXGIFactory1<IDXGIFactory2>();
        var candidates = new List<(IDXGIAdapter1 adapter, IDXGIOutput? output)>();
        for (uint i = 0; Factory.EnumAdapters1(i, out IDXGIAdapter1 adapter).Success; i++)
        {
            var desc = adapter.Description1;
            if ((desc.Flags & AdapterFlags.Software) != 0) { adapter.Dispose(); continue; }
            IDXGIOutput? match = null;
            for (uint j = 0; adapter.EnumOutputs(j, out IDXGIOutput output).Success; j++)
            {
                if (match == null && string.Equals(output.Description.DeviceName, OutputName, StringComparison.OrdinalIgnoreCase))
                    match = output;
                else
                    output.Dispose();
            }
            AppLog.Info($"adapter[{i}] {desc.Description} owns={(match != null)}");
            candidates.Add((adapter, match));
        }

        var owner = candidates.FirstOrDefault(c => c.output != null);
        try
        {
            if (owner.output == null)
                throw new CaptureUnavailableException($"DXGI 找不到螢幕 {OutputName} 對應的 output", DXGI_ERROR_UNSUPPORTED);

            // 擁有 output 的 adapter 優先，其餘當後備
            var ordered = candidates.OrderByDescending(c => c.output != null).ToList();
            Exception? last = null;
            foreach (var (adapter, _) in ordered)
            {
                try
                {
                    CreateDevice(adapter);
                    _output = owner.output.QueryInterface<IDXGIOutput1>();
                    UpdateSize();
                    AdapterName = adapter.Description1.Description;
                    CreateDuplication();
                    AppLog.Info($"Desktop Duplication OK：{OutputName} on {AdapterName} ({Width}x{Height})");
                    return;
                }
                catch (SharpGenException ex)
                {
                    last = ex;
                    AppLog.Info($"DuplicateOutput 失敗 on {adapter.Description1.Description}: 0x{ex.ResultCode.Code:X8}");
                    _output?.Dispose(); _output = null!;
                    Context?.Dispose(); Device?.Dispose();
                    Context = null!; Device = null!;
                }
            }
            int hr = last is SharpGenException sg ? sg.ResultCode.Code : DXGI_ERROR_UNSUPPORTED;
            throw new CaptureUnavailableException($"所有顯示卡都無法建立 Desktop Duplication (0x{hr:X8})", hr, last);
        }
        finally
        {
            foreach (var (adapter, output) in candidates) { output?.Dispose(); adapter.Dispose(); }
        }
    }

    private void CreateDevice(IDXGIAdapter1 adapter)
    {
        var levels = new[] { FeatureLevel.Level_11_1, FeatureLevel.Level_11_0, FeatureLevel.Level_10_1 };
        D3D11.D3D11CreateDevice(adapter, DriverType.Unknown, DeviceCreationFlags.BgraSupport, levels,
            out ID3D11Device device, out ID3D11DeviceContext ctx).CheckError();
        Device = device;
        Context = ctx;
    }

    private void UpdateSize()
    {
        var r = _output.Description.DesktopCoordinates;
        Width = r.Right - r.Left;
        Height = r.Bottom - r.Top;
    }

    private void CreateDuplication() => _dup = _output.DuplicateOutput(Device);

    public AcquireResult Acquire(uint timeoutMs)
    {
        if (_dup == null && !TryRecreate()) return AcquireResult.AccessLost;

        Result r = _dup!.AcquireNextFrame(timeoutMs, out OutduplFrameInfo info, out IDXGIResource? resource);
        if (r.Code == DXGI_ERROR_WAIT_TIMEOUT) return AcquireResult.Timeout;
        if (r.Failure)
        {
            AppLog.Info($"AcquireNextFrame 0x{r.Code:X8} → 重建 duplication");
            resource?.Dispose();
            _dup.Dispose(); _dup = null;
            if (r.Code is DXGI_ERROR_DEVICE_REMOVED or DXGI_ERROR_DEVICE_RESET)
                throw new CaptureUnavailableException("顯示卡裝置遺失", r.Code);
            return AcquireResult.AccessLost;
        }

        bool newImage = info.LastPresentTime != 0;
        try
        {
            if (newImage && resource != null)
            {
                using var tex = resource.QueryInterface<ID3D11Texture2D>();
                EnsureDesktopTexture(tex.Description);
                Context.CopyResource(_desktop!, tex);
                LastFrameQpc = info.LastPresentTime;
                ProtectedContentMasked = info.ProtectedContentMaskedOut;
            }
            else LastFrameQpc = 0;

            if (info.LastMouseUpdateTime != 0)
            {
                Cursor.Visible = info.PointerPosition.Visible;
                Cursor.X = info.PointerPosition.Position.X;
                Cursor.Y = info.PointerPosition.Position.Y;
            }
            if (info.PointerShapeBufferSize > 0) ReadPointerShape(info.PointerShapeBufferSize);
        }
        finally
        {
            resource?.Dispose();
            _dup.ReleaseFrame();
        }
        return newImage ? AcquireResult.NewFrame : AcquireResult.CursorOnly;
    }

    private bool TryRecreate()
    {
        try
        {
            UpdateSize();
            CreateDuplication();
            return true;
        }
        catch (SharpGenException ex)
        {
            // 安全桌面（UAC / 鎖定畫面）期間會失敗，下一輪再試
            if (ex.ResultCode.Code is DXGI_ERROR_DEVICE_REMOVED or DXGI_ERROR_DEVICE_RESET)
                throw new CaptureUnavailableException("顯示卡裝置遺失", ex.ResultCode.Code, ex);
            Thread.Sleep(100);
            return false;
        }
    }

    private void EnsureDesktopTexture(Texture2DDescription src)
    {
        if (_desktop != null)
        {
            var d = _desktop.Description;
            if (d.Width == src.Width && d.Height == src.Height && d.Format == src.Format) return;
            CurrentFrame?.Dispose(); _desktop.Dispose();
        }
        var desc = new Texture2DDescription(src.Format, src.Width, src.Height, arraySize: 1, mipLevels: 1,
            bindFlags: BindFlags.ShaderResource, usage: ResourceUsage.Default);
        _desktop = Device.CreateTexture2D(desc);
        CurrentFrame = Device.CreateShaderResourceView(_desktop);
        Width = (int)src.Width; Height = (int)src.Height;
    }

    private unsafe void ReadPointerShape(uint size)
    {
        if (_shapeBuffer.Length < size) _shapeBuffer = new byte[size];
        OutduplPointerShapeInfo si;
        fixed (byte* p = _shapeBuffer)
            _dup!.GetFramePointerShape(size, (IntPtr)p, out _, out si).CheckError();
        Cursor.Shape = CursorShapeConverter.Convert((int)si.Type, (int)si.Width, (int)si.Height, (int)si.Pitch, si.HotSpot.X, si.HotSpot.Y, _shapeBuffer);
        Cursor.ShapeVersion++;
    }

    public void Dispose()
    {
        CurrentFrame?.Dispose();
        _desktop?.Dispose();
        _dup?.Dispose();
        _output?.Dispose();
        Context?.ClearState();
        Context?.Dispose();
        Device?.Dispose();
        Factory?.Dispose();
    }
}
