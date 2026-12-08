using System.Diagnostics;
using System.Text.Json;
using LaptopMirroring.Core.Capture;
using LaptopMirroring.Core.Diagnostics;
using LaptopMirroring.Core.Displays;
using LaptopMirroring.Core.Mirroring;
using LaptopMirroring.Core.Rendering;

// 量測工具：用正式版的 MirrorSession 比較 DDA / WGC 的 fps 與上屏延遲。
// 用法：CaptureBench --capture dda|wgc|auto [--seconds 10] [--target 2] [--stats out.json] [--log out.log]
internal static class Program
{
    [System.Runtime.InteropServices.DllImport("kernel32.dll")]
    private static extern uint SetThreadExecutionState(uint flags);

    [STAThread]
    private static int Main(string[] args)
    {
        string Arg(string name, string def) { int i = Array.IndexOf(args, name); return i >= 0 && i + 1 < args.Length ? args[i + 1] : def; }
        var pref = CaptureSourceFactory.ParsePreference(Arg("--capture", "auto"));
        double seconds = double.Parse(Arg("--seconds", "10"), System.Globalization.CultureInfo.InvariantCulture);
        string statsPath = Arg("--stats", "bench.json");
        AppLog.Init(Arg("--log", Path.Combine(AppContext.BaseDirectory, "bench.log")));
        ApplicationConfiguration.Initialize();
        // 量測期間保持螢幕開啟（螢幕省電關閉時 DWM 不再合成，擷取不到任何新畫面）
        SetThreadExecutionState(0x80000000 | 0x2 | 0x1); // ES_CONTINUOUS | ES_DISPLAY_REQUIRED | ES_SYSTEM_REQUIRED

        var displays = DisplayEnumerator.GetDisplays();
        string sourceArg = Arg("--source", "");
        var source = displays.FirstOrDefault(d => d.Number.ToString() == sourceArg) ?? displays.First(d => d.IsPrimary);
        string targetArg = Arg("--target", "");
        // --target 可以等於 --source：E3.2「原地翻轉」可行性測試（輸出視窗排除擷取，擷取到的是它底下的內容）
        var target = displays.FirstOrDefault(d => d.Number.ToString() == targetArg) ?? displays.FirstOrDefault(d => d.GdiName != source.GdiName);
        if (target == null) { File.WriteAllText(statsPath, "{\"error\":\"需要第二個螢幕\"}"); return 2; }

        using var stimulus = new StimulusForm(source.Bounds);
        var session = new MirrorSession();
        var fps = new List<double>();
        Exception? fault = null;
        var coalesced = new List<double>();
        session.StatsUpdated += s => { lock (fps) { fps.Add(s.Fps); coalesced.Add(s.CoalescedPerSec); } };
        // 端到端量測：從擷取畫面讀回刺激視窗印出的時間碼（與擷取 API 的時間戳無關，DDA / WGC 可公平比較）
        var reader = new TimecodeReader(stimulus, source.Bounds);
        session.FrameStampOverride = reader.Read;
        session.Faulted += (_, ex) => { fault = ex; };

        // 不用 WinForms Timer：刺激視窗持續重繪時 WM_PAINT 會餓死 WM_TIMER。改用背景執行緒 + BeginInvoke（投遞訊息優先）
        stimulus.Shown += (_, _) =>
        {
            session.Start(new MirrorSessionOptions(source.GdiName, target.Bounds, FlipMode.Horizontal, TargetGdiName: target.GdiName, Capture: pref,
                Pacing: !args.Contains("--no-pacing"), RefreshOverrideHz: int.Parse(Arg("--pace-hz", "0"))));
            new Thread(() => { Thread.Sleep(TimeSpan.FromSeconds(seconds)); stimulus.BeginInvoke(stimulus.Close); }) { IsBackground = true }.Start();
        };
        Application.Run(stimulus);
        session.Stop();

        var lat = session.AllLatencies.Skip(60).ToList(); // 去掉約前 1 秒暖機
        lat.Sort();
        double P(double p) => lat.Count == 0 ? double.NaN : Math.Round(lat[Math.Min(lat.Count - 1, (int)(lat.Count * p))], 2);
        List<double> f; lock (fps) f = fps.Skip(1).ToList();
        var result = new
        {
            preference = pref.ToString(),
            backend = session.BackendName,
            adapter = session.AdapterName,
            reason = session.CaptureReason,
            source = source.GdiName,
            target = target.GdiName,
            seconds,
            error = fault?.Message,
            fpsAvg = f.Count == 0 ? double.NaN : Math.Round(f.Average(), 1),
            fpsMin = f.Count == 0 ? double.NaN : Math.Round(f.Min(), 1),
            latencySamples = lat.Count,
            latencyAvgMs = lat.Count == 0 ? double.NaN : Math.Round(lat.Average(), 2),
            latencyP50Ms = P(0.5),
            latencyP95Ms = P(0.95),
            latencyMaxMs = lat.Count == 0 ? double.NaN : Math.Round(lat[^1], 2),
            pacing = !args.Contains("--no-pacing"),
            paceHz = int.Parse(Arg("--pace-hz", "0")),
            coalescedPerSecAvg = coalesced.Count < 2 ? double.NaN : Math.Round(coalesced.Skip(1).Average(), 1),
            latencyDefinition = "刺激視窗繪製（時間碼）→ 讀稿機螢幕 vblank（DXGI GetFrameStatistics）",
            timecodeDecoded = reader.Decoded,
            timecodeFailed = reader.Failed,
        };
        File.WriteAllText(statsPath, JsonSerializer.Serialize(result, new JsonSerializerOptions
        {
            WriteIndented = true,
            NumberHandling = System.Text.Json.Serialization.JsonNumberHandling.AllowNamedFloatingPointLiterals,
            Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        }));
        AppLog.Close();
        return fault == null ? 0 : 1;
    }
}

/// <summary>
/// 刺激視窗每次重繪時，把「繪製當下的 QPC（0.1ms 單位的低 32 位元）」畫成 32 個黑白方塊；
/// 這裡從擷取到的畫面讀回並解碼，得到該畫面內容的產生時間。
/// </summary>
internal sealed class TimecodeReader(StimulusForm stimulus, PixelRect sourceBounds)
{
    private Vortice.Direct3D11.ID3D11Texture2D? _staging;
    private Point _origin = new(-1, -1);
    public int Decoded, Failed;

    public long Read(ICaptureSource cap)
    {
        if (cap.CurrentFrame == null) return 0;
        if (_origin.X < 0)
        {
            var p = (Point)stimulus.Invoke(() => stimulus.PointToScreen(new Point(StimulusForm.CodeX, StimulusForm.CodeY)));
            _origin = new Point(p.X - sourceBounds.Left, p.Y - sourceBounds.Top);
        }
        int w = StimulusForm.CodeBits * StimulusForm.Cell, h = StimulusForm.Cell;
        if (_origin.X < 0 || _origin.Y < 0 || _origin.X + w > cap.Width || _origin.Y + h > cap.Height) return 0;

        var ctx = cap.Context;
        _staging ??= cap.Device.CreateTexture2D(new Vortice.Direct3D11.Texture2DDescription(
            Vortice.DXGI.Format.B8G8R8A8_UNorm, (uint)w, (uint)h, 1, 1, Vortice.Direct3D11.BindFlags.None,
            Vortice.Direct3D11.ResourceUsage.Staging, Vortice.Direct3D11.CpuAccessFlags.Read));
        using var res = cap.CurrentFrame.Resource;
        ctx.CopySubresourceRegion(_staging, 0, 0, 0, 0, res, 0,
            new Vortice.Mathematics.Box(_origin.X, _origin.Y, 0, _origin.X + w, _origin.Y + h, 1));
        var map = ctx.Map(_staging, 0, Vortice.Direct3D11.MapMode.Read);
        uint low = 0;
        bool ok = true;
        unsafe
        {
            byte* row = (byte*)map.DataPointer + (h / 2) * map.RowPitch;
            for (int b = 0; b < StimulusForm.CodeBits; b++)
            {
                byte g = row[(b * StimulusForm.Cell + StimulusForm.Cell / 2) * 4 + 1];
                if (g is > 64 and < 192) ok = false; // 灰色 = 讀到混合畫面
                if (g >= 128) low |= 1u << b;
            }
        }
        ctx.Unmap(_staging, 0);
        if (!ok) { Failed++; return 0; }

        // 以目前時間補回高位元
        long unit = Stopwatch.Frequency / 10000;
        long now = Stopwatch.GetTimestamp() / unit;
        long full = (now & ~0xFFFFFFFFL) | low;
        if (full > now) full -= 1L << 32;
        if (now - full > 10000) { Failed++; return 0; } // 超過 1 秒視為解碼錯誤
        Decoded++;
        return full * unit;
    }
}

/// <summary>持續重繪的刺激視窗，讓桌面每一幀都有變化（擷取 API 只在畫面變化時送新畫面）。</summary>
internal sealed class StimulusForm : Form
{
    public const int CodeBits = 32, Cell = 8, CodeX = 10, CodeY = 70;
    private long _frames;
    private readonly Font _font = new("Consolas", 28, FontStyle.Bold);

    public StimulusForm(PixelRect screen)
    {
        Text = "CaptureBench 刺激視窗";
        StartPosition = FormStartPosition.Manual;
        Bounds = new Rectangle(screen.Left + 80, screen.Top + 80, 640, 360);
        DoubleBuffered = true;
        BackColor = Color.White;
        // 有人同時在操作時，Windows 不讓新視窗搶前景，刺激視窗會被蓋住 → 一律 topmost
        TopMost = true;
    }

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int cx, int cy, uint flags);

    protected override void OnShown(EventArgs e)
    {
        base.OnShown(e);
        SetWindowPos(Handle, new IntPtr(-1), 0, 0, 0, 0, 0x1 | 0x2 | 0x10); // HWND_TOPMOST, NOSIZE|NOMOVE|NOACTIVATE
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        // 時間碼：繪製當下的 QPC（0.1ms 單位）低 32 位元
        uint code = (uint)(Stopwatch.GetTimestamp() / (Stopwatch.Frequency / 10000));
        for (int b = 0; b < CodeBits; b++)
            e.Graphics.FillRectangle((code >> b & 1) != 0 ? Brushes.White : Brushes.Black, CodeX + b * Cell, CodeY, Cell, Cell);
        _frames++;
        int w = ClientSize.Width, h = ClientSize.Height;
        int x = (int)((Stopwatch.GetTimestamp() * 400 / Stopwatch.Frequency) % Math.Max(1, w - 60));
        e.Graphics.FillRectangle(Brushes.OrangeRed, x, 100, 60, h - 100);
        e.Graphics.DrawString($"LEFT ← frame {_frames}", _font, Brushes.Black, 10, 10);
        Invalidate();
    }

    protected override void Dispose(bool disposing) { if (disposing) _font.Dispose(); base.Dispose(disposing); }
}
