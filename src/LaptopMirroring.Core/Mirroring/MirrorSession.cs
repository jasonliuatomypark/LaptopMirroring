using System.Diagnostics;
using LaptopMirroring.Core.Capture;
using LaptopMirroring.Core.Diagnostics;
using LaptopMirroring.Core.Displays;
using LaptopMirroring.Core.Rendering;
using static LaptopMirroring.Core.Native.Win32;

namespace LaptopMirroring.Core.Mirroring;

public sealed record MirrorSessionOptions(
    string SourceGdiName,
    PixelRect TargetBounds,
    FlipMode Flip,
    int VSync = 1,
    string? TargetGdiName = null,
    CapturePreference Capture = CapturePreference.Auto,
    bool Pacing = true,
    int RefreshOverrideHz = 0,    // 量測工具用：假裝讀稿機是這個更新率
    ScaleMode Scale = ScaleMode.Fit,
    OutputAlign Align = OutputAlign.Center);

public enum SessionFault { CaptureUnavailable, Unexpected }

/// <summary>每秒一次的統計。Fps = 實際送出張數；延遲 = 擷取時間 → 讀稿機螢幕 vblank（GetFrameStatistics）。</summary>
public sealed record SessionStats(double Fps, double LatencyAvgMs, double LatencyP95Ms, int LatencySamples, double CoalescedPerSec = 0, int RefreshHz = 0);

/// <summary>
/// 一次「開始鏡像 → 停止」的工作階段。在專屬執行緒上建立擷取來源、輸出視窗與渲染器，
/// 所有事件都在該執行緒觸發，UI 端需自行切回 UI 執行緒。
/// </summary>
public sealed class MirrorSession : IDisposable
{
    private readonly CaptureSourceFactory _factory;
    private Thread? _thread;
    private volatile bool _stop;
    private volatile int _flip;
    private volatile bool _redraw;
    private readonly List<double> _allLatencies = new();
    private volatile OutputWindow? _window;

    public event Action? FirstFrame;
    public event Action<SessionStats>? StatsUpdated;
    public event Action<SessionFault, Exception>? Faulted;
    public event Action? ProtectedContentDetected;

    public string? BackendName { get; private set; }
    public string? AdapterName { get; private set; }
    /// <summary>為什麼選這個擷取來源（含自動切換原因）＋來源補充說明（例如黃框狀態）。</summary>
    public string? CaptureReason { get; private set; }
    public bool ExcludedFromCapture { get; private set; }
    public MirrorSessionOptions? Options { get; private set; }
    public SessionStats? LastStats { get; private set; }

    /// <summary>
    /// 量測工具用：每張新畫面擷取後呼叫（在工作階段執行緒），回傳此畫面的「內容產生時間」（QPC）取代擷取 API 的時間戳；
    /// 回傳 0 表示沿用 ICaptureSource.LastFrameQpc。正式 App 不使用。
    /// </summary>
    public Func<ICaptureSource, long>? FrameStampOverride { get; set; }

    public MirrorSession(CaptureSourceFactory? factory = null) => _factory = factory ?? CaptureSourceFactory.Default;

    public FlipMode Flip
    {
        get => (FlipMode)_flip;
        set { _flip = (int)value; _redraw = true; }
    }

    private volatile int _scale, _align = (int)OutputAlign.Center;
    /// <summary>R9：鏡像中即時切換縮放方式。</summary>
    public ScaleMode Scale
    {
        get => (ScaleMode)_scale;
        set { _scale = (int)value; _redraw = true; }
    }
    /// <summary>R9：鏡像中即時切換對齊位置。</summary>
    public OutputAlign Align
    {
        get => (OutputAlign)_align;
        set { _align = (int)value; _redraw = true; }
    }

    public bool IsRunning => _thread is { IsAlive: true };

    /// <summary>整個工作階段所有的上屏延遲樣本（毫秒），量測工具用。</summary>
    public IReadOnlyList<double> AllLatencies { get { lock (_allLatencies) return _allLatencies.ToList(); } }

    /// <summary>E3.2：讓輸出視窗重新置頂（UI 執行緒定期呼叫）。</summary>
    public void ReassertTopmost() => _window?.ReassertTopmost();

    /// <summary>來源與輸出是同一個螢幕（原地翻轉）。</summary>
    public bool IsInPlace => Options is { } o && o.TargetGdiName != null && string.Equals(o.SourceGdiName, o.TargetGdiName, StringComparison.OrdinalIgnoreCase);

    public void Start(MirrorSessionOptions options)
    {
        if (IsRunning) throw new InvalidOperationException("工作階段已在執行");
        Options = options;
        _flip = (int)options.Flip;
        _scale = (int)options.Scale;
        _align = (int)options.Align;
        _stop = false;
        _thread = new Thread(() => Run(options)) { IsBackground = true, Name = "MirrorSession", Priority = ThreadPriority.AboveNormal };
        _thread.Start();
    }

    public void Stop()
    {
        _stop = true;
        if (_thread != null && _thread != Thread.CurrentThread && !_thread.Join(3000))
            AppLog.Info("MirrorSession 執行緒 3 秒內未結束");
        _thread = null;
    }

    private void Run(MirrorSessionOptions o)
    {
        timeBeginPeriod(1);
        ICaptureSource? cap = null;
        OutputWindow? window = null;
        MirrorRenderer? renderer = null;
        try
        {
            AppLog.Info($"開始鏡像：{o.SourceGdiName} → {o.TargetGdiName} {o.TargetBounds} flip={o.Flip} capture={o.Capture}");
            window = new OutputWindow(o.TargetBounds);
            _window = window;
            ExcludedFromCapture = window.ExcludedFromCapture;
            var selection = _factory.Create(new CaptureRequest(o.SourceGdiName, o.TargetGdiName, o.Capture));
            cap = selection.Source;
            BackendName = cap.BackendName;
            AdapterName = cap.AdapterName;
            CaptureReason = string.IsNullOrEmpty(cap.Notes) ? selection.Reason : $"{selection.Reason}；{cap.Notes}";
            renderer = new MirrorRenderer(cap, window.Handle, o.TargetBounds.Width, o.TargetBounds.Height, Flip);
            renderer.Clear();
            renderer.Present(0);

            bool haveFrame = false, firstSent = false, protectedNotified = false;
            int presents = 0;
            // E3.3：每個讀稿機刷新週期最多送出一次（合併新畫面與游標更新）
            int refreshHz = o.RefreshOverrideHz > 0 ? o.RefreshOverrideHz
                : o.TargetGdiName != null ? DisplayEnumerator.GetRefreshRate(o.TargetGdiName) : 0;
            var pacer = new PresentPacer(o.Pacing ? refreshHz : 0); // Pacing=false：舊行為（每個事件都送出），量測比較用
            long secCoalescedBase = 0;
            double NowMs() => Stopwatch.GetTimestamp() * 1000.0 / Stopwatch.Frequency;
            AppLog.Info($"讀稿機更新率 {refreshHz}Hz → 送出間隔至少 {pacer.MinIntervalMs:F1}ms");
            var secLatencies = new List<double>();
            long secStart = Stopwatch.GetTimestamp();

            while (!_stop)
            {
                OutputWindow.PumpMessages();
                var r = cap.Acquire((uint)pacer.AcquireTimeoutMs(NowMs()));
                switch (r)
                {
                    case AcquireResult.NewFrame: haveFrame = true; pacer.MarkDirty(newFrame: true); break;
                    case AcquireResult.CursorOnly: if (haveFrame) pacer.MarkDirty(newFrame: false); break;
                    case AcquireResult.AccessLost: break;
                }
                if (haveFrame && _redraw) { _redraw = false; pacer.MarkDirty(newFrame: false); }

                if (haveFrame && pacer.ShouldPresent(NowMs()))
                {
                    bool newFrame = pacer.HasNewFrame;
                    renderer.Flip = Flip;
                    renderer.Scale = Scale;
                    renderer.Align = Align;
                    renderer.Render(cap);
                    renderer.Present(o.VSync);
                    pacer.OnPresented(NowMs());
                    if (newFrame)
                    {
                        long stamp = FrameStampOverride?.Invoke(cap) ?? 0;
                        renderer.TrackPresent(stamp > 0 ? stamp : cap.LastFrameQpc);
                    }
                    presents++;
                    if (!firstSent) { firstSent = true; FirstFrame?.Invoke(); }
                    if (!protectedNotified && cap.ProtectedContentMasked) { protectedNotified = true; ProtectedContentDetected?.Invoke(); }
                }
                if (renderer.PollDisplayLatency() is double ms)
                {
                    secLatencies.Add(ms);
                    lock (_allLatencies) _allLatencies.Add(ms);
                }

                long now = Stopwatch.GetTimestamp();
                double sec = (now - secStart) / (double)Stopwatch.Frequency;
                if (sec >= 1.0)
                {
                    secLatencies.Sort();
                    LastStats = new SessionStats(
                        presents / sec,
                        secLatencies.Count == 0 ? double.NaN : secLatencies.Average(),
                        secLatencies.Count == 0 ? double.NaN : secLatencies[Math.Min(secLatencies.Count - 1, (int)(secLatencies.Count * 0.95))],
                        secLatencies.Count,
                        (pacer.Coalesced - secCoalescedBase) / sec,
                        refreshHz);
                    secCoalescedBase = pacer.Coalesced;
                    StatsUpdated?.Invoke(LastStats);
                    presents = 0; secLatencies.Clear(); secStart = now;
                }
            }
            AppLog.Info("停止鏡像（使用者要求）");
        }
        catch (CaptureUnavailableException ex)
        {
            AppLog.Info($"擷取無法使用：{ex.Message} (0x{ex.HResult32:X8})");
            if (!_stop) Faulted?.Invoke(SessionFault.CaptureUnavailable, ex);
        }
        catch (Exception ex)
        {
            AppLog.Info($"鏡像例外：{ex}");
            if (!_stop) Faulted?.Invoke(SessionFault.Unexpected, ex);
        }
        finally
        {
            _window = null;
            renderer?.Dispose();
            window?.Dispose();
            cap?.Dispose();
            timeEndPeriod(1);
        }
    }

    public void Dispose() => Stop();
}
