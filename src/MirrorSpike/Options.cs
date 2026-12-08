namespace MirrorSpike;

public enum FlipMode { Horizontal, Vertical, Both }

/// <summary>命令列參數。</summary>
public sealed class Options
{
    public string? SourceDevice;      // 例如 \.\DISPLAY1；null = 主螢幕
    public string? TargetDevice;      // 例如 \.\DISPLAY2；null = 第一個非來源螢幕
    public bool ForceWindowed;        // 強制用一般視窗輸出（單螢幕測試模式）
    public double Seconds;            // >0 時自動結束並寫出統計
    public bool Stimulus;             // 在來源螢幕開一個持續動畫的視窗，用來量測 fps / 延遲
    public bool NoExclude;            // 不套用 WDA_EXCLUDEFROMCAPTURE（示範鏡中鏡）
    public bool SimulateUnsupported;  // 模擬 DuplicateOutput 回傳 DXGI_ERROR_UNSUPPORTED
    public int VSync = 1;
    public bool Waitable;             // E3.1：等待 swap chain 可用後才取畫面（frame latency waitable object），減少 Present 阻塞造成的延遲
    public int ForceAdapter = -1;     // 只用指定 adapter 建立裝置（驗證跨 GPU 會失敗）
    public FlipMode Flip = FlipMode.Horizontal;
    public string? LogPath;
    public string? StatsPath;

    public static Options Parse(string[] args)
    {
        var o = new Options();
        for (int i = 0; i < args.Length; i++)
        {
            string a = args[i].ToLowerInvariant();
            string Next() => i + 1 < args.Length ? args[++i] : throw new ArgumentException($"{a} 缺少參數值");
            switch (a)
            {
                case "--source": o.SourceDevice = NormalizeDevice(Next()); break;
                case "--target": o.TargetDevice = NormalizeDevice(Next()); break;
                case "--windowed": o.ForceWindowed = true; break;
                case "--seconds": o.Seconds = double.Parse(Next(), System.Globalization.CultureInfo.InvariantCulture); break;
                case "--stimulus": o.Stimulus = true; break;
                case "--no-exclude": o.NoExclude = true; break;
                case "--simulate-unsupported": o.SimulateUnsupported = true; break;
                case "--adapter": o.ForceAdapter = int.Parse(Next()); break;
                case "--vsync": o.VSync = int.Parse(Next()); break;
                case "--waitable": o.Waitable = true; break;
                case "--flip":
                    o.Flip = Next().ToLowerInvariant() switch
                    {
                        "h" => FlipMode.Horizontal,
                        "v" => FlipMode.Vertical,
                        "hv" or "vh" => FlipMode.Both,
                        var x => throw new ArgumentException($"未知的 --flip 值：{x}")
                    };
                    break;
                case "--log": o.LogPath = Next(); break;
                case "--stats": o.StatsPath = Next(); break;
                default: throw new ArgumentException($"未知參數：{args[i]}");
            }
        }
        return o;
    }

    // 允許輸入 "2" 代表 \.\DISPLAY2
    private static string NormalizeDevice(string s) =>
        int.TryParse(s, out int n) ? $@"\.\DISPLAY{n}" : s;
}
