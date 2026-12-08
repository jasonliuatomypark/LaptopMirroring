using System.Diagnostics;

namespace MirrorSpike;

/// <summary>
/// 輸出視窗：有外接螢幕時為無邊框全螢幕（非獨佔，讓 DWM 可走 independent flip），
/// 只有一個螢幕時為可縮放的一般視窗（測試模式）。
/// 一律套用 WDA_EXCLUDEFROMCAPTURE，避免被 Desktop Duplication 擷取而形成鏡中鏡。
/// </summary>
internal sealed class FramePresentationModeHolder { public string? Value; }

public sealed class OutputForm : Form
{
    private readonly Options _opt;
    private readonly DuplicationCapture _cap;
    private readonly string _sourceName, _targetName;
    private Thread? _thread;
    private volatile bool _stop;
    private volatile int _pendingW, _pendingH;
    public Stats Stats { get; } = new();
    public bool Excluded { get; private set; }
    public uint AffinityApplied { get; private set; }

    public OutputForm(Options opt, DuplicationCapture cap, Screen source, Screen? target)
    {
        _opt = opt; _cap = cap;
        _sourceName = source.DeviceName;
        _targetName = target?.DeviceName ?? "(視窗模式)";
        SetStyle(ControlStyles.Opaque | ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint, true);
        BackColor = Color.Black;
        StartPosition = FormStartPosition.Manual;
        KeyPreview = true;

        if (target != null)
        {
            Text = "MirrorSpike 輸出";
            FormBorderStyle = FormBorderStyle.None;
            Bounds = target.Bounds;
            TopMost = true;
            ShowInTaskbar = false;
        }
        else
        {
            Text = "MirrorSpike 輸出（測試視窗，Esc 關閉）";
            FormBorderStyle = FormBorderStyle.Sizable;
            var b = source.WorkingArea;
            int w = b.Width / 2, h = b.Height / 2;
            Bounds = new Rectangle(b.Right - w - 40, b.Bottom - h - 40, w, h);
        }
        _pendingW = ClientSize.Width; _pendingH = ClientSize.Height;
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        if (_opt.NoExclude) { Log.Info("WDA: 依參數不套用（--no-exclude）"); return; }
        if (Native.SetWindowDisplayAffinity(Handle, Native.WDA_EXCLUDEFROMCAPTURE))
            Excluded = true;
        else
        {
            int err = System.Runtime.InteropServices.Marshal.GetLastWin32Error();
            Log.Info($"WDA_EXCLUDEFROMCAPTURE 失敗 (win32 {err})，改用 WDA_MONITOR（擷取端會看到黑塊）");
            Native.SetWindowDisplayAffinity(Handle, Native.WDA_MONITOR);
        }
        Native.GetWindowDisplayAffinity(Handle, out uint aff);
        AffinityApplied = aff;
        Log.Info($"WDA: GetWindowDisplayAffinity = 0x{aff:X2}");
    }

    protected override void OnPaintBackground(PaintEventArgs e) { /* 交給 D3D */ }

    protected override void OnResize(EventArgs e)
    {
        base.OnResize(e);
        if (WindowState != FormWindowState.Minimized) { _pendingW = ClientSize.Width; _pendingH = ClientSize.Height; }
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (e.KeyCode == Keys.Escape) Close();
        base.OnKeyDown(e);
    }

    protected override void OnShown(EventArgs e)
    {
        base.OnShown(e);
        IntPtr hwnd = Handle;
        _thread = new Thread(() => RenderLoop(hwnd)) { IsBackground = true, Name = "MirrorRender", Priority = ThreadPriority.AboveNormal };
        _thread.Start();
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        _stop = true;
        _thread?.Join(2000);
        base.OnFormClosing(e);
    }

    private void RenderLoop(IntPtr hwnd)
    {
        try
        {
            using var renderer = new MirrorRenderer(_cap, hwnd, _pendingW, _pendingH, _opt.Flip, _opt.Waitable);
            bool haveFrame = false;
            FramePresentationModeHolder lastMode = new();
            double Ms(long t0) => (Stopwatch.GetTimestamp() - t0) * 1000.0 / Stopwatch.Frequency;
            while (!_stop)
            {
                bool resized = false;
                int w = _pendingW, h = _pendingH;
                if (w > 0 && h > 0) { renderer.Resize(w, h); resized = true; }

                // --waitable：先等 swap chain 能接受下一張，再去拿「最新」的桌面畫面，Present 就不會阻塞
                long t0 = Stopwatch.GetTimestamp();
                if (renderer.WaitHandle != IntPtr.Zero) Native.WaitForSingleObjectEx(renderer.WaitHandle, 100, true);
                double waitMs = Ms(t0);
                long t1 = Stopwatch.GetTimestamp();
                var r = _cap.Acquire(16);
                double acqMs = Ms(t1);
                switch (r)
                {
                    case DuplicationCapture.AcquireResult.NewFrame:
                    case DuplicationCapture.AcquireResult.CursorOnly:
                        if (r == DuplicationCapture.AcquireResult.NewFrame) haveFrame = true;
                        if (!haveFrame) break;
                        long t2 = Stopwatch.GetTimestamp();
                        renderer.Render(_cap);
                        double renderMs = Ms(t2);
                        long t3 = Stopwatch.GetTimestamp();
                        renderer.Present(_opt.VSync);
                        Stats.OnStages(waitMs, acqMs, renderMs, Ms(t3));
                        Stats.OnPresent(r == DuplicationCapture.AcquireResult.NewFrame, _cap.LastPresentQpc);
                        renderer.TrackPresent(_cap.LastPresentQpc);
                        break;
                    case DuplicationCapture.AcquireResult.Timeout:
                        Stats.TotalTimeouts++;
                        // 桌面沒變化就不重畫；但視窗大小改變時要用上一張畫面重畫
                        if (haveFrame && resized && renderer.ConsumeResizeFlag())
                        {
                            renderer.Render(_cap);
                            renderer.Present(_opt.VSync);
                        }
                        break;
                    case DuplicationCapture.AcquireResult.AccessLost:
                        Stats.TotalAccessLost++;
                        haveFrame = false;
                        break;
                }

                if (renderer.PollDisplayLatency() is double dl)
                {
                    Stats.OnDisplayed(dl);
                    var mode = renderer.PresentationMode()?.ToString();
                    if (mode != lastMode.Value)
                    {
                        Log.Info($"呈現方式 {lastMode.Value ?? "-"} → {mode ?? "n/a"}（Composed = 經 DWM 合成；Overlay / None = 直接上屏，少一幀）");
                        lastMode.Value = mode; Stats.PresentationMode = mode;
                    }
                }
                var line = Stats.Tick();
                if (line != null)
                {
                    Log.Info(line);
                    double fps = Stats.LastFps;
                    BeginInvoke(() => { if (FormBorderStyle != FormBorderStyle.None) Text = $"MirrorSpike 輸出（測試視窗）— {fps:F0} fps"; });
                }
            }
        }
        catch (Exception ex)
        {
            Log.Info($"render loop 例外：{ex}");
            BeginInvoke(Close);
        }
    }
}
