namespace LaptopMirroring.Core.Mirroring;

/// <summary>
/// E3.3：送出節流。把「新畫面／游標移動／重畫要求」合併，每個讀稿機刷新週期最多送出一次。
/// - 筆電 120Hz、讀稿機 60Hz 時，GPU 繪製量減半；游標快速移動（log 中每秒上百次的游標更新）會被合併。
/// - 等待期間繼續呼叫 Acquire（擷取端會把多次更新合併成最新的一張），所以送出的永遠是最新內容，不增加延遲：
///   原本這段時間也是卡在 Present 等垂直同步。
/// 純邏輯、以毫秒時間戳驅動，方便單元測試。
/// </summary>
public sealed class PresentPacer
{
    /// <summary>容許比刷新週期早一點點送出，避免剛好錯過下一個 vblank。</summary>
    private const double Slack = 0.9;
    private const int IdleTimeoutMs = 16;

    private readonly double _minIntervalMs;
    private double _lastPresentMs = double.NegativeInfinity;

    public bool Dirty { get; private set; }
    /// <summary>合併的事件中有沒有新畫面（決定要不要量上屏延遲）。</summary>
    public bool HasNewFrame { get; private set; }
    public long Events { get; private set; }
    public long Presents { get; private set; }
    /// <summary>被合併掉（沒有單獨送出）的事件數。</summary>
    public long Coalesced => Math.Max(0, Events - Presents);

    /// <param name="refreshHz">讀稿機更新率；0 或未知時不節流（只靠垂直同步）。</param>
    public PresentPacer(double refreshHz) =>
        _minIntervalMs = refreshHz > 1 ? 1000.0 / refreshHz * Slack : 0;

    public double MinIntervalMs => _minIntervalMs;

    public void MarkDirty(bool newFrame)
    {
        Dirty = true;
        HasNewFrame |= newFrame;
        Events++;
    }

    /// <summary>下一次 Acquire 最多等多久：有待送內容時只等到可以送出為止。</summary>
    public int AcquireTimeoutMs(double nowMs)
    {
        if (!Dirty) return IdleTimeoutMs;
        double remaining = _lastPresentMs + _minIntervalMs - nowMs;
        return remaining <= 0 ? 0 : (int)Math.Ceiling(remaining);
    }

    public bool ShouldPresent(double nowMs) => Dirty && nowMs - _lastPresentMs >= _minIntervalMs;

    public void OnPresented(double nowMs)
    {
        _lastPresentMs = nowMs;
        Dirty = false;
        HasNewFrame = false;
        Presents++;
    }
}
