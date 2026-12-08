using System.Diagnostics;
using System.Text.Json;

namespace MirrorSpike;

/// <summary>fps 與延遲統計。延遲 = DWM 呈現該桌面畫面（LastPresentTime）到我們 Present() 返回的時間。</summary>
public sealed class Stats
{
    private readonly List<double> _latencies = new();
    private readonly List<double> _fpsPerSecond = new();
    private readonly List<double> _display = new();
    private int _displayReported;

    /// <summary>桌面畫面產生 → 輸出螢幕 vblank（GetFrameStatistics.SyncQPCTime）。</summary>
    public void OnDisplayed(double ms) => _display.Add(ms);

    private string DisplaySummary()
    {
        var src = _display.Skip(_displayReported).ToList();
        _displayReported = _display.Count;
        if (src.Count == 0) return "n/a";
        src.Sort();
        return $"avg {src.Average():F1}ms p95 {src[(int)(src.Count * 0.95)]:F1}ms (n={src.Count})";
    }
    private long _secondStart = Stopwatch.GetTimestamp();
    private int _presentsThisSecond, _framesThisSecond;
    private readonly long _start = Stopwatch.GetTimestamp();

    // E3.1 分段計時（毫秒）：等 swap chain（--waitable）/ 取畫面等待 / CPU 繪製 / Present 阻塞
    private double _sWait, _sAcquire, _sRender, _sPresent; private int _sN;
    public void OnStages(double waitMs, double acquireMs, double renderMs, double presentMs)
    { _sWait += waitMs; _sAcquire += acquireMs; _sRender += renderMs; _sPresent += presentMs; _sN++; }
    public string? PresentationMode;

    public long TotalPresents, TotalNewFrames, TotalCursorOnly, TotalTimeouts, TotalAccessLost;
    public double LastFps { get; private set; }

    public void OnPresent(bool newFrame, long lastPresentQpc)
    {
        TotalPresents++; _presentsThisSecond++;
        if (newFrame)
        {
            TotalNewFrames++; _framesThisSecond++;
            if (lastPresentQpc > 0)
            {
                double ms = (Stopwatch.GetTimestamp() - lastPresentQpc) * 1000.0 / Stopwatch.Frequency;
                if (ms >= 0 && ms < 1000) lock (_latencies) _latencies.Add(ms);
            }
        }
        else TotalCursorOnly++;
    }

    /// <summary>每秒呼叫一次（render thread），回傳一行摘要或 null。</summary>
    public string? Tick()
    {
        long now = Stopwatch.GetTimestamp();
        double sec = (now - _secondStart) / (double)Stopwatch.Frequency;
        if (sec < 1.0) return null;
        LastFps = _presentsThisSecond / sec;
        double captureFps = _framesThisSecond / sec;
        _fpsPerSecond.Add(LastFps);
        string stages = _sN == 0 ? "" : $" | 分段 等待 {_sWait / _sN:F1} 取畫面 {_sAcquire / _sN:F1} 繪製 {_sRender / _sN:F1} Present {_sPresent / _sN:F1}ms | 呈現 {PresentationMode ?? "?"}";
        _sWait = _sAcquire = _sRender = _sPresent = 0; _sN = 0;
        string line = $"present {LastFps:F1} fps | 新畫面 {captureFps:F1} fps | 送出延遲 {LatencySummary(lastOnly: true)} | 上屏延遲 {DisplaySummary()}{stages}";
        _presentsThisSecond = 0; _framesThisSecond = 0; _secondStart = now;
        return line;
    }

    private int _lastReported;
    private string LatencySummary(bool lastOnly)
    {
        lock (_latencies)
        {
            var src = lastOnly ? _latencies.Skip(_lastReported).ToList() : _latencies.ToList();
            if (lastOnly) _lastReported = _latencies.Count;
            if (src.Count == 0) return "n/a";
            src.Sort();
            return $"avg {src.Average():F1}ms p95 {src[(int)(src.Count * 0.95)]:F1}ms";
        }
    }

    public object Summary(string adapter, string source, string target, int vsync, bool excluded)
    {
        double elapsed = (Stopwatch.GetTimestamp() - _start) / (double)Stopwatch.Frequency;
        List<double> lat;
        lock (_latencies) { lat = _latencies.ToList(); }
        lat.Sort();
        var disp = _display.Skip(Math.Min(_display.Count, 30)).ToList(); // 去掉暖機約前 0.5 秒
        disp.Sort();
        double P(double p) => lat.Count == 0 ? double.NaN : lat[Math.Min(lat.Count - 1, (int)(lat.Count * p))];
        // 忽略第一秒（暖機）
        var fps = _fpsPerSecond.Skip(1).ToList();
        return new
        {
            adapter, source, target, vsync, excludeFromCapture = excluded,
            elapsedSec = Math.Round(elapsed, 2),
            totalPresents = TotalPresents, totalNewFrames = TotalNewFrames, totalCursorOnly = TotalCursorOnly,
            totalTimeouts = TotalTimeouts, totalAccessLost = TotalAccessLost,
            fpsAvg = fps.Count == 0 ? double.NaN : Math.Round(fps.Average(), 1),
            fpsMin = fps.Count == 0 ? double.NaN : Math.Round(fps.Min(), 1),
            latencySamples = lat.Count,
            latencyAvgMs = lat.Count == 0 ? double.NaN : Math.Round(lat.Average(), 2),
            latencyP50Ms = Math.Round(P(0.50), 2),
            latencyP95Ms = Math.Round(P(0.95), 2),
            latencyMaxMs = lat.Count == 0 ? double.NaN : Math.Round(lat[^1], 2),
            displayLatencySamples = disp.Count,
            displayLatencyAvgMs = disp.Count == 0 ? double.NaN : Math.Round(disp.Average(), 2),
            displayLatencyP50Ms = disp.Count == 0 ? double.NaN : Math.Round(disp[disp.Count / 2], 2),
            displayLatencyP95Ms = disp.Count == 0 ? double.NaN : Math.Round(disp[Math.Min(disp.Count - 1, (int)(disp.Count * 0.95))], 2),
            displayLatencyMaxMs = disp.Count == 0 ? double.NaN : Math.Round(disp[^1], 2),
        };
    }

    public static string ToJson(object o) => JsonSerializer.Serialize(o, new JsonSerializerOptions
    {
        WriteIndented = true,
        NumberHandling = System.Text.Json.Serialization.JsonNumberHandling.AllowNamedFloatingPointLiterals,
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    });
}
