using System.Diagnostics;

namespace MirrorSpike;

internal static class Program
{
    [STAThread]
    private static int Main(string[] args)
    {
        Options opt;
        try { opt = Options.Parse(args); }
        catch (ArgumentException ex) { MessageBox.Show(ex.Message + "\n\n" + Usage, "MirrorSpike"); return 1; }

        ApplicationConfiguration.Initialize(); // PerMonitorV2 DPI（見 csproj）
        Log.Init(opt.LogPath);
        Native.timeBeginPeriod(1);
        Log.Info($"MirrorSpike 啟動：{Environment.OSVersion} args=[{string.Join(' ', args)}]");

        // E3.1：環境資訊（判斷是否在 x64 模擬下執行、更新率、電源狀態）
        var ps = SystemInformation.PowerStatus;
        Log.Info($"環境：行程 {System.Runtime.InteropServices.RuntimeInformation.ProcessArchitecture} / 作業系統 {System.Runtime.InteropServices.RuntimeInformation.OSArchitecture}"
                 + $"{(System.Runtime.InteropServices.RuntimeInformation.ProcessArchitecture != System.Runtime.InteropServices.RuntimeInformation.OSArchitecture ? "（模擬執行）" : "（原生）")}"
                 + $" | 電源 {ps.PowerLineStatus} 電量 {ps.BatteryLifePercent:P0} | .NET {Environment.Version} | waitable={opt.Waitable}");
        var screens = Screen.AllScreens;
        foreach (var s in screens) Log.Info($"screen {s.DeviceName} {s.Bounds} primary={s.Primary} {Native.RefreshRate(s.DeviceName)}Hz");
        var source = screens.FirstOrDefault(s => s.DeviceName.Equals(opt.SourceDevice, StringComparison.OrdinalIgnoreCase))
                     ?? Screen.PrimaryScreen!;
        Screen? target = null;
        if (!opt.ForceWindowed)
        {
            target = screens.FirstOrDefault(s => s.DeviceName.Equals(opt.TargetDevice, StringComparison.OrdinalIgnoreCase))
                     ?? screens.FirstOrDefault(s => s.DeviceName != source.DeviceName);
            if (target != null && target.DeviceName == source.DeviceName) target = null;
        }
        Log.Info($"來源 {source.DeviceName} → 輸出 {target?.DeviceName ?? "(視窗模式)"} flip={opt.Flip} vsync={opt.VSync}");

        DuplicationCapture cap;
        try
        {
            cap = new DuplicationCapture(source.DeviceName, opt.SimulateUnsupported, opt.ForceAdapter);
        }
        catch (DuplicationUnsupportedException ex)
        {
            // 正式版：此時切換到 Windows.Graphics.Capture 擷取路徑（見 Spike 報告），Spike 僅提示
            Log.Info($"[FALLBACK] Desktop Duplication 無法使用：{ex.Message} → 正式版應改用 Windows.Graphics.Capture");
            WriteStats(opt, new { error = "DXGI_ERROR_UNSUPPORTED", hr = $"0x{ex.Hr:X8}", message = ex.Message, fallback = "Windows.Graphics.Capture" });
            if (opt.Seconds <= 0) MessageBox.Show(ex.Message, "MirrorSpike — 擷取失敗");
            Log.Close();
            return 2;
        }

        using (cap)
        {
            StimulusForm? stim = opt.Stimulus ? new StimulusForm(source.Bounds) : null;
            using var form = new OutputForm(opt, cap, source, target);
            if (opt.Seconds > 0)
            {
                var t = new System.Windows.Forms.Timer { Interval = (int)(opt.Seconds * 1000) };
                t.Tick += (_, _) => { t.Stop(); form.Close(); };
                t.Start();
            }
            stim?.Show();
            Application.Run(form);
            stim?.Dispose();

            var summary = form.Stats.Summary(cap.AdapterName, source.DeviceName, target?.DeviceName ?? "window", opt.VSync, form.Excluded);
            WriteStats(opt, summary);
            Log.Info("summary: " + Stats.ToJson(summary));
        }
        Native.timeEndPeriod(1);
        Log.Close();
        return 0;
    }

    private static void WriteStats(Options opt, object o)
    {
        if (opt.StatsPath != null) File.WriteAllText(opt.StatsPath, Stats.ToJson(o));
    }

    private const string Usage =
        "用法：MirrorSpike [--source N] [--target N] [--windowed] [--flip h|v|hv] [--vsync 0|1] [--adapter N]\n" +
        "                  [--seconds S] [--stimulus] [--waitable] [--no-exclude] [--simulate-unsupported] [--log path] [--stats path]";
}
