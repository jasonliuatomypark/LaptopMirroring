using System.Runtime.InteropServices;
using SharpGen.Runtime;
using Vortice.Direct3D;
using Vortice.Direct3D11;
using Vortice.DXGI;

namespace MirrorSpike;

/// <summary>擷取失敗且 Desktop Duplication 無法使用（需要改走 Windows.Graphics.Capture 備案）。</summary>
public sealed class DuplicationUnsupportedException(string message, int hresult) : Exception(message)
{
    public int Hr { get; } = hresult;
}

public sealed class CursorShape
{
    public int Width, Height, HotX, HotY;
    public byte[] Bgra = [];  // Width*Height*4，非預乘 alpha
}

/// <summary>
/// DXGI Desktop Duplication 封裝：
/// 依照來源螢幕找到「擁有該 output 的 adapter」並在該 adapter 上建立 D3D11 裝置，
/// 這是避免混合顯卡 DXGI_ERROR_UNSUPPORTED 的第一道處理。
/// </summary>
public sealed class DuplicationCapture : IDisposable
{
    public ID3D11Device Device { get; private set; } = null!;
    public ID3D11DeviceContext Context { get; private set; } = null!;
    public IDXGIFactory2 Factory { get; private set; } = null!;
    public string AdapterName { get; private set; } = "";
    public string OutputName { get; }
    public int Width { get; private set; }
    public int Height { get; private set; }

    /// <summary>最近一張桌面影像（我們自己的副本，可當 SRV）。</summary>
    public ID3D11Texture2D? Desktop { get; private set; }
    public ID3D11ShaderResourceView? DesktopSrv { get; private set; }

    // 游標狀態（座標相對於來源螢幕左上角）
    public bool CursorVisible { get; private set; }
    public int CursorX { get; private set; }
    public int CursorY { get; private set; }
    public CursorShape? Cursor { get; private set; }
    public int CursorShapeVersion { get; private set; }

    /// <summary>最近一張畫面在 DWM 端的呈現時間（QPC）。0 = 本次只有游標更新。</summary>
    public long LastPresentQpc { get; private set; }

    private IDXGIOutput1 _output = null!;
    private IDXGIOutputDuplication? _dup;
    private readonly bool _simulateUnsupported;
    private byte[] _shapeBuffer = new byte[64 * 64 * 4];

    private readonly int _forceAdapter;

    public DuplicationCapture(string outputDeviceName, bool simulateUnsupported, int forceAdapter = -1)
    {
        OutputName = outputDeviceName;
        _simulateUnsupported = simulateUnsupported;
        _forceAdapter = forceAdapter;
        Initialize();
    }

    private void Initialize()
    {
        Factory = DXGI.CreateDXGIFactory1<IDXGIFactory2>();

        // 1) 列舉所有 adapter / output，找出擁有來源螢幕的那一張卡
        var candidates = new List<(IDXGIAdapter1 adapter, IDXGIOutput? output, int index)>();
        for (uint i = 0; Factory.EnumAdapters1(i, out IDXGIAdapter1 adapter).Success; i++)
        {
            var desc = adapter.Description1;
            Log.Info($"adapter[{i}] {desc.Description} flags={desc.Flags} vram={desc.DedicatedVideoMemory / 1048576}MB");
            IDXGIOutput? match = null;
            for (uint j = 0; adapter.EnumOutputs(j, out IDXGIOutput output).Success; j++)
            {
                var od = output.Description;
                Log.Info($"  output[{j}] {od.DeviceName} {od.DesktopCoordinates.Left},{od.DesktopCoordinates.Top} {od.DesktopCoordinates.Right - od.DesktopCoordinates.Left}x{od.DesktopCoordinates.Bottom - od.DesktopCoordinates.Top} attached={od.AttachedToDesktop}");
                if (match == null && string.Equals(od.DeviceName, OutputName, StringComparison.OrdinalIgnoreCase))
                    match = output;
                else
                    output.Dispose();
            }
            if ((desc.Flags & AdapterFlags.Software) != 0) { match?.Dispose(); adapter.Dispose(); continue; }
            candidates.Add((adapter, match, (int)i));
        }

        // 擁有 output 的 adapter 排第一，其餘當後備
        candidates.Sort((a, b) => (b.output != null).CompareTo(a.output != null));
        var owner = candidates.FirstOrDefault(c => c.output != null);
        if (owner.output == null)
            throw new DuplicationUnsupportedException($"DXGI 找不到螢幕 {OutputName} 對應的 output（可能是間接顯示驅動或 USB 虛擬螢幕）", Native.DXGI_ERROR_UNSUPPORTED);

        Exception? last = null;
        foreach (var (adapter, output, index) in candidates)
        {
            if (_forceAdapter >= 0 && index != _forceAdapter) continue;
            // 對於沒有 output 的 adapter，仍以 owner 的 output 嘗試（理論上會失敗，記錄下來供 Spike 報告參考）
            var outp = output ?? owner.output;
            try
            {
                CreateDevice(adapter);
                _output = outp.QueryInterface<IDXGIOutput1>();
                var od = _output.Description;
                Width = od.DesktopCoordinates.Right - od.DesktopCoordinates.Left;
                Height = od.DesktopCoordinates.Bottom - od.DesktopCoordinates.Top;
                AdapterName = adapter.Description1.Description;
                CreateDuplication();
                Log.Info($"DuplicateOutput OK on adapter '{AdapterName}' ({Width}x{Height})");
                break;
            }
            catch (Exception ex) when (ex is SharpGenException or DuplicationUnsupportedException)
            {
                last = ex;
                Log.Info($"DuplicateOutput failed on '{adapter.Description1.Description}': {Describe(ex)}");
                _output?.Dispose(); _output = null!;
                Context?.Dispose(); Device?.Dispose();
                Context = null!; Device = null!;
            }
        }
        foreach (var (adapter, output, _) in candidates) { output?.Dispose(); adapter.Dispose(); }

        if (_dup == null)
        {
            int hr = last is SharpGenException sg ? sg.ResultCode.Code : last is DuplicationUnsupportedException du ? du.Hr : 0;
            throw new DuplicationUnsupportedException(
                $"所有 adapter 都無法建立 Desktop Duplication（{Describe(last)}）。" +
                "混合顯卡筆電請到 Windows 設定 > 系統 > 顯示器 > 圖形，把本程式設為「省電」，或改用 Windows.Graphics.Capture 備案。", hr);
        }
    }

    private void CreateDevice(IDXGIAdapter1 adapter)
    {
        var levels = new[] { FeatureLevel.Level_11_1, FeatureLevel.Level_11_0, FeatureLevel.Level_10_1 };
        var r = D3D11.D3D11CreateDevice(adapter, DriverType.Unknown, DeviceCreationFlags.BgraSupport, levels,
            out ID3D11Device device, out ID3D11DeviceContext ctx);
        r.CheckError();
        Device = device;
        Context = ctx;
    }

    private void CreateDuplication()
    {
        if (_simulateUnsupported)
            throw new DuplicationUnsupportedException("模擬 DXGI_ERROR_UNSUPPORTED（--simulate-unsupported）", Native.DXGI_ERROR_UNSUPPORTED);
        _dup = _output.DuplicateOutput(Device);
        var dd = _dup.Description;
        Log.Info($"duplication desc: {dd.ModeDescription.Width}x{dd.ModeDescription.Height} fmt={dd.ModeDescription.Format} inSysMem={dd.DesktopImageInSystemMemory} rot={dd.Rotation}");
    }

    public enum AcquireResult { NewFrame, CursorOnly, Timeout, AccessLost }

    /// <summary>取得下一張畫面，複製成自己的貼圖並更新游標狀態。</summary>
    public AcquireResult Acquire(uint timeoutMs)
    {
        if (_dup == null)
        {
            if (!TryRecreate()) return AcquireResult.AccessLost;
        }

        Result r = _dup!.AcquireNextFrame(timeoutMs, out OutduplFrameInfo info, out IDXGIResource? resource);
        if (r.Code == Native.DXGI_ERROR_WAIT_TIMEOUT) return AcquireResult.Timeout;
        if (r.Code == Native.DXGI_ERROR_ACCESS_LOST || r.Code == Native.E_ACCESSDENIED || r.Failure)
        {
            Log.Info($"AcquireNextFrame 0x{r.Code:X8} -> 重建 duplication");
            resource?.Dispose();
            _dup.Dispose(); _dup = null;
            return AcquireResult.AccessLost;
        }

        bool newImage = info.LastPresentTime != 0;
        try
        {
            if (newImage && resource != null)
            {
                using var tex = resource.QueryInterface<ID3D11Texture2D>();
                EnsureDesktopTexture(tex.Description);
                Context.CopyResource(Desktop!, tex);
                LastPresentQpc = info.LastPresentTime;
            }
            else
            {
                LastPresentQpc = 0;
            }

            if (info.LastMouseUpdateTime != 0)
            {
                CursorVisible = info.PointerPosition.Visible;
                CursorX = info.PointerPosition.Position.X;
                CursorY = info.PointerPosition.Position.Y;
            }
            if (info.PointerShapeBufferSize > 0)
                ReadPointerShape(info.PointerShapeBufferSize);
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
            var od = _output.Description;
            Width = od.DesktopCoordinates.Right - od.DesktopCoordinates.Left;
            Height = od.DesktopCoordinates.Bottom - od.DesktopCoordinates.Top;
            CreateDuplication();
            return true;
        }
        catch (SharpGenException ex)
        {
            // 安全桌面（UAC / Ctrl+Alt+Del）期間會失敗，下一輪再試
            Log.Info($"重建 duplication 失敗：{Describe(ex)}");
            Thread.Sleep(100);
            return false;
        }
    }

    private void EnsureDesktopTexture(Texture2DDescription src)
    {
        if (Desktop != null)
        {
            var d = Desktop.Description;
            if (d.Width == src.Width && d.Height == src.Height && d.Format == src.Format) return;
            DesktopSrv?.Dispose(); Desktop.Dispose();
        }
        var desc = new Texture2DDescription(src.Format, src.Width, src.Height, arraySize: 1, mipLevels: 1,
            bindFlags: BindFlags.ShaderResource, usage: ResourceUsage.Default);
        Desktop = Device.CreateTexture2D(desc);
        DesktopSrv = Device.CreateShaderResourceView(Desktop);
        Log.Info($"desktop texture {src.Width}x{src.Height} {src.Format}");
    }

    private unsafe void ReadPointerShape(uint size)
    {
        if (_shapeBuffer.Length < size) _shapeBuffer = new byte[size];
        OutduplPointerShapeInfo si;
        fixed (byte* p = _shapeBuffer)
        {
            _dup!.GetFramePointerShape(size, (IntPtr)p, out _, out si).CheckError();
        }
        Cursor = ConvertShape(si, _shapeBuffer);
        CursorShapeVersion++;
    }

    /// <summary>
    /// 把三種游標格式轉成 BGRA（非預乘）。XOR 反相像素無法單純用 alpha 混合表現，
    /// Spike 先近似為黑色不透明（白底文字游標可正常看到）。
    /// </summary>
    internal static CursorShape ConvertShape(OutduplPointerShapeInfo si, byte[] buf)
    {
        int type = (int)si.Type;
        int w = (int)si.Width, pitch = (int)si.Pitch;
        int h = type == 1 ? (int)si.Height / 2 : (int)si.Height;
        var outp = new byte[w * h * 4];
        for (int y = 0; y < h; y++)
        for (int x = 0; x < w; x++)
        {
            int o = (y * w + x) * 4;
            byte b, g, r, a;
            if (type == 1) // MONOCHROME：上半 AND mask，下半 XOR mask
            {
                int bit = 0x80 >> (x % 8);
                bool and = (buf[y * pitch + x / 8] & bit) != 0;
                bool xor = (buf[(y + h) * pitch + x / 8] & bit) != 0;
                if (and && !xor) { b = g = r = 0; a = 0; }          // 透明
                else if (!and && !xor) { b = g = r = 0; a = 255; }  // 黑
                else if (!and && xor) { b = g = r = 255; a = 255; } // 白
                else { b = g = r = 0; a = 255; }                    // 反相 → 近似黑
            }
            else
            {
                int i = y * pitch + x * 4;
                b = buf[i]; g = buf[i + 1]; r = buf[i + 2]; a = buf[i + 3];
                if (type == 4) // MASKED_COLOR：alpha=0 直接取代、alpha=0xFF 與底色 XOR
                {
                    if (a == 0) a = 255;
                    else { a = (b | g | r) == 0 ? (byte)0 : (byte)255; if (a != 0) { b = g = r = 0; } }
                }
            }
            outp[o] = b; outp[o + 1] = g; outp[o + 2] = r; outp[o + 3] = a;
        }
        return new CursorShape { Width = w, Height = h, HotX = si.HotSpot.X, HotY = si.HotSpot.Y, Bgra = outp };
    }

    public static string Describe(Exception? ex) => ex switch
    {
        SharpGenException sg => $"HRESULT 0x{sg.ResultCode.Code:X8} {Name(sg.ResultCode.Code)}",
        DuplicationUnsupportedException du => $"{du.Message} (0x{du.Hr:X8})",
        null => "無",
        _ => ex.Message
    };

    public static string Name(int hr) => hr switch
    {
        Native.DXGI_ERROR_UNSUPPORTED => "DXGI_ERROR_UNSUPPORTED",
        Native.DXGI_ERROR_NOT_CURRENTLY_AVAILABLE => "DXGI_ERROR_NOT_CURRENTLY_AVAILABLE",
        Native.DXGI_ERROR_ACCESS_LOST => "DXGI_ERROR_ACCESS_LOST",
        Native.E_ACCESSDENIED => "E_ACCESSDENIED",
        _ => ""
    };

    public void Dispose()
    {
        DesktopSrv?.Dispose();
        Desktop?.Dispose();
        _dup?.Dispose();
        _output?.Dispose();
        Context?.ClearState();
        Context?.Dispose();
        Device?.Dispose();
        Factory?.Dispose();
    }
}
