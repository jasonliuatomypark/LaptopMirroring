using System.Windows;
using LaptopMirroring.Core.Diagnostics;

namespace LaptopMirroring.App;

public partial class App : Application
{
    private const string MutexName = @"Local\LaptopMirroring.SingleInstance";
    private const string ActivateEventName = @"Local\LaptopMirroring.Activate";
    private Mutex? _mutex;
    private EventWaitHandle? _activate;
    private AppController? _controller;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        // 單一執行個體：第二次啟動時只把既有的主視窗帶到前景
        _mutex = new Mutex(true, MutexName, out bool created);
        if (!created)
        {
            try { EventWaitHandle.OpenExisting(ActivateEventName).Set(); } catch (WaitHandleCannotBeOpenedException) { }
            Shutdown();
            return;
        }
        _activate = new EventWaitHandle(false, EventResetMode.AutoReset, ActivateEventName);

        AppLog.Init();
        AppLog.Info($"讀稿機鏡像 啟動 {typeof(App).Assembly.GetName().Version} on {Environment.OSVersion} ({System.Runtime.InteropServices.RuntimeInformation.ProcessArchitecture} 行程 / {System.Runtime.InteropServices.RuntimeInformation.OSArchitecture} 系統)");
        DispatcherUnhandledException += (_, args) =>
        {
            AppLog.Info($"未處理例外：{args.Exception}");
            args.Handled = true;
        };
        AppDomain.CurrentDomain.UnhandledException += (_, args) =>
        {
            Core.Input.CursorConfiner.EmergencyRelease(); // E4：當機也要解除游標限制
            AppLog.Info($"致命例外：{args.ExceptionObject}");
        };
        AppDomain.CurrentDomain.ProcessExit += (_, _) => Core.Input.CursorConfiner.EmergencyRelease();

        // 隱藏參數：--capture auto|dda|wgc（測試 WGC 備案用）
        int ci = Array.FindIndex(e.Args, a => a.Equals("--capture", StringComparison.OrdinalIgnoreCase));
        var capture = Core.Capture.CaptureSourceFactory.ParsePreference(ci >= 0 && ci + 1 < e.Args.Length ? e.Args[ci + 1] : null);
        if (capture != Core.Capture.CapturePreference.Auto) AppLog.Info($"擷取方式強制為 {capture}");
        bool simulateClone = e.Args.Any(a => a.Equals("--simulate-clone", StringComparison.OrdinalIgnoreCase));
        int si = Array.FindIndex(e.Args, a => a.Equals("--simulate-ui", StringComparison.OrdinalIgnoreCase));
        string? simulateUi = si >= 0 && si + 1 < e.Args.Length ? e.Args[si + 1].ToLowerInvariant() : null;
        _controller = new AppController { CapturePreference = capture, SimulateClone = simulateClone, SimulateUi = simulateUi };
        _controller.Start(showMainWindow: !e.Args.Contains("--tray"));

        var activate = _activate;
        new Thread(() =>
        {
            while (activate.WaitOne())
                Dispatcher.BeginInvoke(() => _controller?.ShowMainWindow());
        }) { IsBackground = true, Name = "ActivateListener" }.Start();
    }

    protected override void OnExit(ExitEventArgs e)
    {
        try { _controller?.Dispose(); }
        finally { Core.Input.CursorConfiner.EmergencyRelease(); }
        AppLog.Close();
        _mutex?.Dispose();
        base.OnExit(e);
    }
}
