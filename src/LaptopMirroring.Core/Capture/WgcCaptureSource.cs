using System.Diagnostics;
using System.Runtime.InteropServices;
using LaptopMirroring.Core.Diagnostics;
using LaptopMirroring.Core.Displays;
using Vortice.Direct3D;
using Vortice.Direct3D11;
using Vortice.DXGI;
using ApiInformation = Windows.Foundation.Metadata.ApiInformation;
using Windows.Graphics.Capture;
using Windows.Graphics.DirectX;
using Windows.Graphics.DirectX.Direct3D11;
using WinRT;

namespace LaptopMirroring.Core.Capture;

/// <summary>
/// Windows.Graphics.Capture 擷取來源（DDA 的備案，ADR 0001 附帶條件）。
/// 由 DWM 提供畫面，不受「裝置必須建在驅動該螢幕的 GPU 上」的限制，可涵蓋混合顯卡 / 跨 GPU。
/// 游標由 WGC 直接畫進畫面（IsCursorCaptureEnabled），渲染端不另外畫。
/// </summary>
public sealed class WgcCaptureSource : ICaptureSource
{
    // ---- COM interop ----
    [ComImport, Guid("3628E81B-3CAC-4C60-B7F4-23CE0E0C3356"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IGraphicsCaptureItemInterop
    {
        IntPtr CreateForWindow([In] IntPtr window, [In] ref Guid iid);
        IntPtr CreateForMonitor([In] IntPtr monitor, [In] ref Guid iid);
    }

    [ComImport, Guid("A9B3D012-3DF2-4EE3-B8D1-8695F457D3C1"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IDirect3DDxgiInterfaceAccess
    {
        IntPtr GetInterface([In] ref Guid iid);
    }

    [DllImport("d3d11.dll", ExactSpelling = true)]
    private static extern int CreateDirect3D11DeviceFromDXGIDevice(IntPtr dxgiDevice, out IntPtr graphicsDevice);

    private static Guid IID_IGraphicsCaptureItem = new("79C3F95B-31F7-4EC2-A464-632EF5D30760");
    private static Guid IID_ID3D11Texture2D = new("6F15AAF2-D208-4E89-9AB4-489535D34F9C");

    // ---- ICaptureSource ----
    public string BackendName => "Windows.Graphics.Capture";
    public string AdapterName { get; private set; } = "";
    public ID3D11Device Device { get; private set; } = null!;
    public ID3D11DeviceContext Context { get; private set; } = null!;
    public IDXGIFactory2 Factory { get; private set; } = null!;
    public int Width { get; private set; }
    public int Height { get; private set; }
    public ID3D11ShaderResourceView? CurrentFrame { get; private set; }
    public CursorState Cursor { get; } = new() { Visible = false }; // 游標已在畫面裡
    public long LastFrameQpc { get; private set; }
    public bool ProtectedContentMasked => false;
    public string Notes { get; internal set; } = "";

    /// <summary>黃色擷取框是否已關閉。</summary>
    public bool BorderDisabled { get; private set; }

    private IDirect3DDevice _winrtDevice = null!;
    private GraphicsCaptureItem _item = null!;
    private Direct3D11CaptureFramePool _pool = null!;
    private GraphicsCaptureSession _session = null!;
    private Windows.Graphics.SizeInt32 _poolSize;
    private ID3D11Texture2D? _frameTex;
    private readonly AutoResetEvent _frameArrived = new(false);

    /// <summary>WGC 可用（Win10 1903+）。</summary>
    public static bool IsSupported
    {
        get
        {
            try { return ApiInformation.IsTypePresent("Windows.Graphics.Capture.GraphicsCaptureSession") && GraphicsCaptureSession.IsSupported(); }
            catch (Exception) { return false; }
        }
    }

    /// <param name="sourceGdiName">要擷取的螢幕（\\.\DISPLAY1）。</param>
    /// <param name="preferAdapterForGdi">D3D 裝置優先建在驅動這個螢幕的 GPU 上（傳讀稿機螢幕可避免跨 GPU 呈現）；null = 系統預設。</param>
    public WgcCaptureSource(string sourceGdiName, string? preferAdapterForGdi = null)
    {
        if (!IsSupported) throw new CaptureUnavailableException("此 Windows 版本不支援 Windows.Graphics.Capture", Native.Win32.DXGI_ERROR_UNSUPPORTED);

        IntPtr hmon = DisplayEnumerator.GetMonitorHandle(sourceGdiName);
        if (hmon == IntPtr.Zero) throw new CaptureUnavailableException($"找不到螢幕 {sourceGdiName}", Native.Win32.DXGI_ERROR_UNSUPPORTED);

        try
        {
            CreateDevice(preferAdapterForGdi);
            _winrtDevice = CreateWinRtDevice(Device);
            _item = CreateItemForMonitor(hmon);
            _poolSize = _item.Size;
            Width = _poolSize.Width; Height = _poolSize.Height;

            _pool = Direct3D11CaptureFramePool.CreateFreeThreaded(_winrtDevice, DirectXPixelFormat.B8G8R8A8UIntNormalized, 2, _poolSize);
            _pool.FrameArrived += (_, _) => _frameArrived.Set();
            _session = _pool.CreateCaptureSession(_item);
            ConfigureSession();
            _session.StartCapture();
            AppLog.Info($"WGC OK：{sourceGdiName} on {AdapterName} ({Width}x{Height}) 黃框關閉={BorderDisabled}");
        }
        catch (CaptureUnavailableException) { Dispose(); throw; }
        catch (Exception ex)
        {
            Dispose();
            throw new CaptureUnavailableException($"Windows.Graphics.Capture 初始化失敗：{ex.Message}", ex.HResult, ex);
        }
    }

    private void CreateDevice(string? preferAdapterForGdi)
    {
        Factory = DXGI.CreateDXGIFactory1<IDXGIFactory2>();
        IDXGIAdapter1? chosen = null;
        if (preferAdapterForGdi != null)
        {
            for (uint i = 0; chosen == null && Factory.EnumAdapters1(i, out IDXGIAdapter1 a).Success; i++)
            {
                bool owns = false;
                for (uint j = 0; a.EnumOutputs(j, out IDXGIOutput o).Success; j++)
                {
                    using (o) owns |= string.Equals(o.Description.DeviceName, preferAdapterForGdi, StringComparison.OrdinalIgnoreCase);
                }
                if (owns) chosen = a; else a.Dispose();
            }
        }
        if (chosen == null) Factory.EnumAdapters1(0, out chosen).CheckError();
        try
        {
            AdapterName = chosen!.Description1.Description;
            var levels = new[] { FeatureLevel.Level_11_1, FeatureLevel.Level_11_0, FeatureLevel.Level_10_1 };
            D3D11.D3D11CreateDevice(chosen, DriverType.Unknown, DeviceCreationFlags.BgraSupport, levels,
                out ID3D11Device device, out ID3D11DeviceContext ctx).CheckError();
            Device = device;
            Context = ctx;
        }
        finally { chosen?.Dispose(); }
    }

    private static IDirect3DDevice CreateWinRtDevice(ID3D11Device device)
    {
        using var dxgiDevice = device.QueryInterface<IDXGIDevice>();
        int hr = CreateDirect3D11DeviceFromDXGIDevice(dxgiDevice.NativePointer, out IntPtr inspectable);
        Marshal.ThrowExceptionForHR(hr);
        try { return WinRT.MarshalInterface<IDirect3DDevice>.FromAbi(inspectable); }
        finally { Marshal.Release(inspectable); }
    }

    private static GraphicsCaptureItem CreateItemForMonitor(IntPtr hmon)
    {
        // CsWinRT：投影類別的靜態 As<T>() 會對 activation factory 做 QueryInterface
        var interop = GraphicsCaptureItem.As<IGraphicsCaptureItemInterop>();
        IntPtr ptr = interop.CreateForMonitor(hmon, ref IID_IGraphicsCaptureItem);
        try { return GraphicsCaptureItem.FromAbi(ptr); }
        finally { Marshal.Release(ptr); }
    }

    private void ConfigureSession()
    {
        // 游標畫進畫面（Win10 2004+ 才能設定；預設就是開）
        if (OperatingSystem.IsWindowsVersionAtLeast(10, 0, 19041))
            _session.IsCursorCaptureEnabled = true;

        // 關閉黃色擷取框：需要 Win11 / Server 2022（20348）+，且要先取得 Borderless 權限
        var notes = new List<string>();
        if (OperatingSystem.IsWindowsVersionAtLeast(10, 0, 20348)
            && ApiInformation.IsPropertyPresent("Windows.Graphics.Capture.GraphicsCaptureSession", "IsBorderRequired"))
        {
            try
            {
                var access = GraphicsCaptureAccess.RequestAccessAsync(GraphicsCaptureAccessKind.Borderless).AsTask().GetAwaiter().GetResult();
                if (access == Windows.Security.Authorization.AppCapabilityAccess.AppCapabilityAccessStatus.Allowed)
                {
                    _session.IsBorderRequired = false;
                    BorderDisabled = true;
                    notes.Add("黃框已關閉");
                }
                else notes.Add($"黃框無法關閉（Borderless 權限：{access}）");
            }
            catch (Exception ex) { notes.Add($"黃框無法關閉（{ex.GetType().Name}: {ex.Message}）"); }
        }
        else notes.Add("黃框無法關閉（此 Windows 版本不支援 IsBorderRequired，需要 Win11 或 20348+）");
        Notes = string.Join("；", notes);
        AppLog.Info($"WGC 設定：{Notes}");
    }

    public AcquireResult Acquire(uint timeoutMs)
    {
        var frame = _pool.TryGetNextFrame();
        if (frame == null)
        {
            if (!_frameArrived.WaitOne((int)timeoutMs)) return AcquireResult.Timeout;
            frame = _pool.TryGetNextFrame();
            if (frame == null) return AcquireResult.Timeout;
        }

        using (frame)
        {
            var size = frame.ContentSize;
            if (size.Width != _poolSize.Width || size.Height != _poolSize.Height)
            {
                // 解析度改變：重建 frame pool，這一張丟掉
                _poolSize = size;
                _pool.Recreate(_winrtDevice, DirectXPixelFormat.B8G8R8A8UIntNormalized, 2, size);
                AppLog.Info($"WGC 解析度改變 → {size.Width}x{size.Height}");
                return AcquireResult.AccessLost;
            }

            var access = frame.Surface.As<IDirect3DDxgiInterfaceAccess>();
            IntPtr texPtr = access.GetInterface(ref IID_ID3D11Texture2D);
            using var tex = new ID3D11Texture2D(texPtr);
            var desc = tex.Description;
            EnsureFrameTexture(desc);
            // ContentSize 可能小於貼圖大小，只複製內容區域
            if (desc.Width == (uint)size.Width && desc.Height == (uint)size.Height)
                Context.CopyResource(_frameTex!, tex);
            else
                Context.CopySubresourceRegion(_frameTex!, 0, 0, 0, 0, tex, 0, new Vortice.Mathematics.Box(0, 0, 0, size.Width, size.Height, 1));

            // SystemRelativeTime 以 QPC 為基準（100ns 單位），換回 QPC 計數供延遲量測
            LastFrameQpc = (long)(frame.SystemRelativeTime.Ticks * (double)Stopwatch.Frequency / TimeSpan.TicksPerSecond);
        }
        return AcquireResult.NewFrame;
    }

    private void EnsureFrameTexture(Texture2DDescription src)
    {
        uint w = (uint)_poolSize.Width, h = (uint)_poolSize.Height;
        if (_frameTex != null)
        {
            var d = _frameTex.Description;
            if (d.Width == w && d.Height == h && d.Format == src.Format) return;
            CurrentFrame?.Dispose(); _frameTex.Dispose();
        }
        var desc = new Texture2DDescription(src.Format, w, h, arraySize: 1, mipLevels: 1,
            bindFlags: BindFlags.ShaderResource, usage: ResourceUsage.Default);
        _frameTex = Device.CreateTexture2D(desc);
        CurrentFrame = Device.CreateShaderResourceView(_frameTex);
        Width = (int)w; Height = (int)h;
    }

    public void Dispose()
    {
        try { _session?.Dispose(); } catch { }
        try { _pool?.Dispose(); } catch { }
        CurrentFrame?.Dispose();
        _frameTex?.Dispose();
        try { (_winrtDevice as IDisposable)?.Dispose(); } catch { }
        Context?.ClearState();
        Context?.Dispose();
        Device?.Dispose();
        Factory?.Dispose();
        _frameArrived.Dispose();
    }
}
