using Vortice.Direct3D11;
using Vortice.DXGI;

namespace LaptopMirroring.Core.Capture;

public enum AcquireResult { NewFrame, CursorOnly, Timeout, AccessLost }

public sealed class CursorShape
{
    public int Width, Height, HotX, HotY;
    public byte[] Bgra = [];  // Width*Height*4，非預乘 alpha
}

/// <summary>擷取來源所處理的游標狀態（座標相對於來源螢幕左上角，實體像素）。</summary>
public sealed class CursorState
{
    public bool Visible;
    public int X, Y;
    public CursorShape? Shape;
    public int ShapeVersion;
}

/// <summary>
/// 擷取來源抽象介面：Desktop Duplication（主要）與 Windows.Graphics.Capture（備案，E3）都實作這個介面，
/// 渲染端只依賴這裡的 D3D11 裝置與 SRV。
/// </summary>
public interface ICaptureSource : IDisposable
{
    string BackendName { get; }
    string AdapterName { get; }
    ID3D11Device Device { get; }
    ID3D11DeviceContext Context { get; }
    IDXGIFactory2 Factory { get; }

    /// <summary>來源畫面寬高（實體像素）。</summary>
    int Width { get; }
    int Height { get; }

    /// <summary>最近一張畫面（擷取端自己的副本，可直接當 SRV）。</summary>
    ID3D11ShaderResourceView? CurrentFrame { get; }
    CursorState Cursor { get; }

    /// <summary>最近一張新畫面在系統端的呈現時間（QPC）。0 = 本次只有游標更新。</summary>
    long LastFrameQpc { get; }

    /// <summary>畫面中有受保護內容被遮蔽（E-PROTECTED 提示用）。</summary>
    bool ProtectedContentMasked { get; }

    /// <summary>補充說明（例如 WGC 黃框是否已關閉），寫進 log 與診斷資訊。</summary>
    string Notes { get; }

    AcquireResult Acquire(uint timeoutMs);
}

/// <summary>擷取方式無法使用（例如混合顯卡的 DXGI_ERROR_UNSUPPORTED），呼叫端應改用備案或顯示 E-CAPTURE。</summary>
public sealed class CaptureUnavailableException(string message, int hresult, Exception? inner = null) : Exception(message, inner)
{
    public int HResult32 { get; } = hresult;
}
