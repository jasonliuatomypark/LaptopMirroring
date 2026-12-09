using System.Diagnostics;
using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Threading;
using LaptopMirroring.App.Services;
using LaptopMirroring.App.ViewModels;
using LaptopMirroring.App.Views;
using LaptopMirroring.Core.Capture;
using LaptopMirroring.Core.Diagnostics;
using LaptopMirroring.Core.Displays;
using LaptopMirroring.Core.Hotkeys;
using LaptopMirroring.Core.Input;
using LaptopMirroring.Core.Mirroring;
using LaptopMirroring.Core.Presentation;
using LaptopMirroring.Core.Rendering;
using LaptopMirroring.Core.Settings;
using LaptopMirroring.Core.Startup;
using Microsoft.Win32;
using Wpf.Ui.Appearance;

namespace LaptopMirroring.App;

/// <summary>
/// App 的中樞（UI 執行緒）：狀態機（spec §4）、螢幕偵測與自動選擇、鏡像工作階段、全域熱鍵、系統匣、設定保存。
/// </summary>
public sealed class AppController : IDisposable
{
    public sealed record UiState(AppState State, IReadOnlyList<DisplayItem> OutputChoices, DisplayItem? Output, MirrorDetail Detail);

    private readonly SettingsStore _store = new();
    private readonly Dispatcher _dispatcher = Dispatcher.CurrentDispatcher;
    private MainViewModel _vm = null!;
    private MainWindow _main = null!;
    private SettingsWindow? _settingsWindow;
    private TrayIconService _tray = null!;
    private HotkeyService _hotkeys = null!;
    private readonly DispatcherTimer _displayDebounce;
    private readonly DispatcherTimer _startTimeout;
    private readonly DispatcherTimer _slideShowWatch;   // E3.2：鏡像中每秒檢查 PowerPoint 放映位置＋輸出視窗重新置頂
    private readonly CursorConfiner _cursor = new();    // E4 / R10：鏡像中把游標限制在來源螢幕
    private ForegroundWatcher? _foregroundWatch;        // 前景／桌面切換時系統會重設 ClipCursor → 立刻重新套用

    private IReadOnlyList<DisplayInfo> _displays = [];
    private List<DisplayItem> _sourceItems = [];
    private List<DisplayItem> _outputItems = [];
    private DisplayItem? _source, _output;

    private AppState _state = AppState.Ready;
    private ErrorCode _error = ErrorCode.None;
    private string _errorDetail = "";
    private SessionStats? _stats;
    private string? _lastCaptureInfo;

    private MirrorSession? _session;
    private DisplayIdentity? _sessionSource, _sessionOutput;
    private PixelRect _sessionOutputBounds;
    private bool _disposed;

    // E3.2
    private bool _cloned;                 // 同步顯示（clone）中
    private bool _inPlace;                // 原地翻轉：來源 = 讀稿機（翻轉讀稿機上的 PowerPoint 放映）
    private IntPtr _slideShowNotified;    // 已經提醒過的放映視窗（同一場放映只提醒一次）
    private bool _slideShowOnOutput;      // W3b：PowerPoint 放映在讀稿機上
    private bool _lastExcludedFromCapture = true;

    public AppSettings Settings { get; private set; } = new();
    private readonly AutoStartManager _autoStart = new();

    /// <summary>擷取方式（隱藏參數 --capture auto|dda|wgc，測試用）。</summary>
    public CapturePreference CapturePreference { get; init; } = CapturePreference.Auto;

    /// <summary>隱藏參數 --simulate-clone：假裝讀稿機是同步顯示（只用來檢查畫面，不會真的切換螢幕）。</summary>
    public bool SimulateClone { get; init; }

    /// <summary>
    /// 隱藏參數 --simulate-ui &lt;狀態&gt;：只切換畫面、不開始鏡像（走查與截圖用）。
    /// noteleprompter | capture | outlost | unknown | hotkey | mirroring | ppt | inplace
    /// </summary>
    public string? SimulateUi { get; init; }

    private void ApplySimulation()
    {
        if (SimulateUi == null) return;
        AppLog.Info($"--simulate-ui {SimulateUi}");
        switch (SimulateUi)
        {
            case "noteleprompter": _state = AppState.NoTeleprompter; break;
            case "capture": _state = AppState.Error; _error = ErrorCode.Capture; break;
            case "outlost": _state = AppState.Error; _error = ErrorCode.OutputLost; break;
            case "unknown": _state = AppState.Error; _error = ErrorCode.Unknown; break;
            case "hotkey": HotkeyFailed = true; _vm.UpdateHotkey(Settings.Hotkey, true); break;
            case "mirroring": _state = AppState.Mirroring; break;
            case "ppt": _state = AppState.Mirroring; _slideShowOnOutput = true; break;
            case "pptdialog" or "pptdialog-na":
                _state = AppState.Mirroring; _slideShowOnOutput = true;
                _lastExcludedFromCapture = SimulateUi == "pptdialog";
                _vm.UpdateInPlaceSupported(_lastExcludedFromCapture);
                _main.Dispatcher.BeginInvoke(ShowSlideShowHelp, System.Windows.Threading.DispatcherPriority.ApplicationIdle);
                break;
            case "inplace":
                _state = AppState.Mirroring; _inPlace = true;
                if (_output != null)
                {
                    var shown = new DisplayItem(_output.Info, $"{_output.ShortName} · PowerPoint 放映");
                    _vm.UpdateDisplays([shown], shown, _outputItems, _output);
                }
                break;
        }
        UpdateViews();
    }
    public bool HotkeyFailed { get; private set; }
    public UiState ViewState => new(_state, _outputItems, _output,
        _state != AppState.Mirroring ? MirrorDetail.Normal : _inPlace ? MirrorDetail.InPlace : _slideShowOnOutput ? MirrorDetail.SlideShowOnOutput : MirrorDetail.Normal);

    public AppController()
    {
        _displayDebounce = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(400) };
        _displayDebounce.Tick += (_, _) => { _displayDebounce.Stop(); RefreshDisplays(); };
        _startTimeout = new DispatcherTimer { Interval = TimeSpan.FromSeconds(8) };
        _startTimeout.Tick += (_, _) => OnStartTimeout();
        _slideShowWatch = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        _slideShowWatch.Tick += (_, _) => CheckSlideShow();
    }

    // =====================================================================
    // 啟動 / 結束
    // =====================================================================

    public void Start(bool showMainWindow)
    {
        Settings = _store.Load();
        ApplySystemTheme();

        _vm = new MainViewModel(this);
        _vm.UpdateFlip(Settings.Flip);

        RepairAutoStart();
        _hotkeys = new HotkeyService();
        _hotkeys.Pressed += ToggleMirror;
        RegisterHotkey(showWarning: true);

        _tray = new TrayIconService(this);

        RefreshDisplays();
        _vm.FirstRunTipOpen = !Settings.FirstRunTipDismissed && DisplaySelector.HasTeleprompterCandidate(_displays);

        SystemEvents.DisplaySettingsChanged += OnDisplaySettingsChanged;
        SystemEvents.UserPreferenceChanged += OnUserPreferenceChanged;

        _main = new MainWindow(_vm);
        _main.HiddenToTray += OnHiddenToTray;
        SystemThemeWatcher.Watch(_main);
        _tray.Show();
        if (showMainWindow) _main.Show();
        UpdateViews();
        ApplySimulation();
    }

    public void Exit()
    {
        AppLog.Info("使用者從系統匣結束");
        StopMirror();
        _settingsWindow?.Close();
        _main.AllowClose = true;
        _main.Close();
        Dispose();
        Application.Current.Shutdown();
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        SystemEvents.DisplaySettingsChanged -= OnDisplaySettingsChanged;
        SystemEvents.UserPreferenceChanged -= OnUserPreferenceChanged;
        try
        {
            var s = _session; _session = null; s?.Stop();
        }
        finally
        {
            // 不論停止過程是否出錯都要解除游標限制
            _foregroundWatch?.Dispose(); _foregroundWatch = null;
            _cursor.Dispose();
        }
        _hotkeys?.Dispose();
        _tray?.Dispose();
    }

    // =====================================================================
    // 螢幕偵測
    // =====================================================================

    private void OnDisplaySettingsChanged(object? sender, EventArgs e) =>
        _dispatcher.BeginInvoke(() => { _displayDebounce.Stop(); _displayDebounce.Start(); });

    private void OnUserPreferenceChanged(object? sender, UserPreferenceChangedEventArgs e)
    {
        if (e.Category is UserPreferenceCategory.General or UserPreferenceCategory.VisualStyle or UserPreferenceCategory.Color)
            _dispatcher.BeginInvoke(() => { ApplySystemTheme(); _tray.RefreshTheme(); });
    }

    public void RefreshDisplays()
    {
        _displays = DisplayEnumerator.GetDisplays();
        if (SimulateClone)
            _displays = [_displays.First(d => d.IsPrimary) with { TargetCount = 2, TargetNames = ["內建螢幕", "讀稿機（模擬）"] }];
        _cloned = DisplayTopology.IsCloned(_displays);
        if (_cloned) AppLog.Info($"偵測到同步顯示：{DisplayTopology.CloneDescription(_displays)}");
        AppLog.Info("螢幕：" + string.Join(" | ", _displays.Select(d => $"{d.GdiName} {d.Bounds} {(d.IsPrimary ? "主" : "")}{(d.IsInternal ? "內建" : "")} '{d.FriendlyName}' x{d.TargetCount}")));

        if (_session != null)
        {
            // 鏡像中：檢查讀稿機 / 來源螢幕是否還在（spec §3.2）
            var src = _sessionSource?.FindIn(_displays);
            var outp = _sessionOutput?.FindIn(_displays);
            if (src == null || outp == null)
            {
                AppLog.Info("鏡像中螢幕中斷連線 → 停止");
                StopMirror(ErrorCode.OutputLost);
                _tray.Notify("讀稿機螢幕已中斷連線", "鏡像已自動停止。請檢查線材，接回後按「開始鏡像」。", warning: true);
            }
            else if (outp.Bounds != _sessionOutputBounds)
            {
                // 解析度 / 位置改變：自動重建輸出，不顯示錯誤
                AppLog.Info($"輸出螢幕範圍改變 {_sessionOutputBounds} → {outp.Bounds}，重建輸出");
                PushDisplays(src.Identity, outp.Identity);
                StopMirror();
                StartMirror();
                return;
            }
            PushDisplays(_sessionSource, _sessionOutput);
            UpdateCursorClip(); // 來源螢幕解析度或位置可能改變
            UpdateViews();
            return;
        }

        PushDisplays(_source?.Info.Identity ?? Settings.Source, _output?.Info.Identity ?? Settings.Output);

        bool hasCandidate = DisplaySelector.HasTeleprompterCandidate(_displays);
        if (_state == AppState.Error && _error == ErrorCode.OutputLost)
        {
            // 讀稿機重新接上 → 回到就緒，不自動重新開始
            if (hasCandidate && _output != null) { _error = ErrorCode.None; _state = AppState.Ready; }
        }
        else if (_state is AppState.Ready or AppState.NoTeleprompter)
        {
            _state = hasCandidate ? AppState.Ready : AppState.NoTeleprompter;
        }
        if (_state == AppState.NoTeleprompter) _vm.HideFirstRunTip();
        UpdateViews();
    }

    private void PushDisplays(DisplayIdentity? preferSource, DisplayIdentity? preferOutput)
    {
        var (src, outp) = DisplaySelector.Choose(_displays, preferSource, preferOutput);
        _sourceItems = _displays.Select(d => new DisplayItem(d)).ToList();
        _source = _sourceItems.FirstOrDefault(i => i.Info.GdiName == src?.GdiName);
        _outputItems = DisplaySelector.OutputCandidates(_displays, _source?.Info).Select(d => new DisplayItem(d)).ToList();
        _output = _outputItems.FirstOrDefault(i => i.Info.GdiName == outp?.GdiName);
        if (_inPlace && _session != null && _output != null)
        {
            // W3c：來源下拉顯示「顯示器 2 · PowerPoint 放映」（只是顯示，_source 仍記住筆電，放映結束後恢復）
            var shown = new DisplayItem(_output.Info, $"{_output.ShortName} · PowerPoint 放映");
            _vm.UpdateDisplays([shown], shown, _outputItems, _output);
            return;
        }
        _vm.UpdateDisplays(_sourceItems, _source, _outputItems, _output);
    }

    public void SelectSource(DisplayInfo info)
    {
        if (_session != null) return;
        PushDisplays(info.Identity, _output?.Info.Identity);
        SaveSelection();
        UpdateViews();
    }

    public void SelectOutput(DisplayInfo info)
    {
        if (_session != null) return;
        PushDisplays(_source?.Info.Identity, info.Identity);
        SaveSelection();
        UpdateViews();
    }

    private void SaveSelection()
    {
        Settings.Source = _source?.Info.Identity;
        Settings.Output = _output?.Info.Identity;
        Save();
    }

    // =====================================================================
    // 鏡像
    // =====================================================================

    public void ToggleMirror()
    {
        if (_state is AppState.Mirroring or AppState.Starting) { _inPlace = false; _slideShowOnOutput = false; StopMirror(); }
        else StartMirror();
    }

    public void StartMirror()
    {
        if (_session != null) return;
        if (_source == null || _output == null || !DisplaySelector.HasTeleprompterCandidate(_displays))
        {
            RefreshDisplays();
            return;
        }

        _error = ErrorCode.None;
        _errorDetail = "";
        _stats = null;
        SaveSelection(); // 按下開始 = 使用者確認了這組來源／輸出，記住它（R8）
        AutoInPlaceAtStart();
        _sessionSource = _inPlace ? _output.Info.Identity : _source.Info.Identity;
        _sessionOutput = _output.Info.Identity;
        _sessionOutputBounds = _output.Info.Bounds;
        SetState(AppState.Starting);

        var session = new MirrorSession();
        session.FirstFrame += () => _dispatcher.BeginInvoke(() => { if (_session == session) OnFirstFrame(); });
        session.StatsUpdated += st => _dispatcher.BeginInvoke(() => { if (_session == session) _stats = st; });
        session.Faulted += (fault, ex) => _dispatcher.BeginInvoke(() => { if (_session == session) OnSessionFaulted(fault, ex); });
        session.ProtectedContentDetected += () => _dispatcher.BeginInvoke(() =>
            _tray.Notify("部分內容無法顯示", "受保護的影片（例如串流平台）在讀稿機上可能是黑色，這是 Windows 的保護機制。"));
        _session = session;
        string sourceGdi = _inPlace ? _output.Info.GdiName : _source.Info.GdiName;
        if (_inPlace) AppLog.Info($"原地翻轉：擷取 {sourceGdi}（讀稿機上的放映）");
        session.Start(new MirrorSessionOptions(sourceGdi, _output.Info.Bounds, Settings.Flip,
            TargetGdiName: _output.Info.GdiName, Capture: CapturePreference, Scale: Settings.Scale, Align: Settings.Align));
        _startTimeout.Start();
    }

    private void OnFirstFrame()
    {
        _startTimeout.Stop();
        _lastCaptureInfo = $"{_session?.BackendName} on {_session?.AdapterName}｜{_session?.CaptureReason}｜排除擷取={_session?.ExcludedFromCapture}";
        AppLog.Info($"鏡像中：{_lastCaptureInfo}");
        _lastExcludedFromCapture = _session?.ExcludedFromCapture ?? true;
        _vm.UpdateInPlaceSupported(_lastExcludedFromCapture);
        InPlaceSupportChanged?.Invoke();
        if (_inPlace && !_lastExcludedFromCapture)
        {
            // 沒有排除擷取就原地翻轉會變成鏡中鏡 → 退回一般模式
            AppLog.Info("原地翻轉需要 WDA_EXCLUDEFROMCAPTURE，此系統不支援 → 改回翻轉筆電畫面");
            _inPlace = false;
            StopMirror(); StartMirror();
            return;
        }
        SetState(AppState.Mirroring);
        if (_inPlace) PushDisplays(_source?.Info.Identity, _output?.Info.Identity); // W3c 來源顯示
        _slideShowWatch.Start();
        UpdateCursorClip();
        UpdateViews(); // 狀態卡加上「滑鼠已限制在…」
    }

    private void OnStartTimeout()
    {
        _startTimeout.Stop();
        if (_state != AppState.Starting) return;
        AppLog.Info("啟動逾時：8 秒內沒有第一張畫面");
        _errorDetail = "啟動逾時：8 秒內沒有收到第一張畫面。";
        StopMirror(ErrorCode.Capture);
    }

    private void OnSessionFaulted(SessionFault fault, Exception ex)
    {
        _errorDetail = ex is CaptureUnavailableException cu ? $"{cu.Message}\nHRESULT 0x{cu.HResult32:X8}\n\n{ex}" : ex.ToString();
        StopMirror(fault == SessionFault.CaptureUnavailable ? ErrorCode.Capture : ErrorCode.Unknown);
        if (!_main.IsVisible)
            _tray.Notify("無法開始鏡像", StatusPresenter.Compute(_state, "", Settings.Flip, _error).Title, warning: true);
    }

    /// <summary>停止鏡像；reason 有值時進入錯誤狀態（W4）。</summary>
    public void StopMirror() => StopMirror(null);

    private void StopMirror(ErrorCode? reason)
    {
        _startTimeout.Stop();
        _slideShowWatch.Stop();
        _slideShowOnOutput = false;
        var s = _session;
        _session = null;
        try { s?.Stop(); }
        finally { UpdateCursorClip(); } // _session 已清掉 → 一定解除
        if (reason is { } r)
        {
            _error = r;
            SetState(AppState.Error);
        }
        else
        {
            _error = ErrorCode.None;
            SetState(DisplaySelector.HasTeleprompterCandidate(_displays) ? AppState.Ready : AppState.NoTeleprompter);
        }
    }

    private void SetState(AppState s)
    {
        _state = s;
        UpdateViews();
    }

    // =====================================================================
    // 游標限制（E4 / R10）
    // =====================================================================

    /// <summary>依目前狀態套用或解除游標限制。所有狀態改變點都呼叫這裡，不在別處直接 Engage/Release。</summary>
    private void UpdateCursorClip()
    {
        var bounds = _session != null ? _sessionSource?.FindIn(_displays)?.Bounds : null;
        bool want = CursorConfinePolicy.ShouldConfine(Settings.ConfineCursor, _session != null && _state == AppState.Mirroring, _inPlace, bounds);
        if (want && bounds is { } b)
        {
            if (_cursor.Target != b)
            {
                _cursor.Engage(b);
                AppLog.Info($"游標限制：套用 {b}");
            }
            if (_foregroundWatch == null)
            {
                _foregroundWatch = new ForegroundWatcher(reason => _cursor.Reassert(reason));
                if (!_foregroundWatch.IsActive) AppLog.Info("游標限制：SetWinEventHook 失敗，只靠看門狗輪詢");
            }
        }
        else if (_cursor.IsEngaged)
        {
            _foregroundWatch?.Dispose(); _foregroundWatch = null;
            _cursor.Release();
            AppLog.Info($"游標限制：解除（本次重新套用 {_cursor.ReapplyCount} 次）");
        }
    }

    // =====================================================================
    // 輸出畫面（R9）與開機自動啟動（R8）
    // =====================================================================

    public void SetScale(ScaleMode mode)
    {
        Settings.Scale = mode;
        Save();
        AppLog.Info($"設定：縮放方式 = {mode}");
        if (_session != null) _session.Scale = mode; // 鏡像中即時生效
    }

    public void SetAlign(OutputAlign align)
    {
        Settings.Align = align;
        Save();
        AppLog.Info($"設定：對齊位置 = {align}");
        if (_session != null) _session.Align = align;
    }

    /// <summary>設定頁預覽用：目前選擇的來源與輸出螢幕大小（原地翻轉時來源 = 讀稿機）。</summary>
    public (PixelRect? Source, PixelRect? Output) PreviewDisplays =>
        (_inPlace && _session != null ? _output?.Info.Bounds : _source?.Info.Bounds, _output?.Info.Bounds);

    public bool IsAutoStartEnabled
    {
        get { try { return _autoStart.IsEnabled(); } catch (Exception ex) { AppLog.Info($"讀取自動啟動失敗：{ex.Message}"); return false; } }
    }

    private static string ExePath => Environment.ProcessPath ?? Path.Combine(AppContext.BaseDirectory, "LaptopMirroring.exe");

    /// <summary>回傳實際結果（寫入登錄檔失敗時回傳 false，讓設定頁把開關切回去）。</summary>
    public bool SetAutoStart(bool on)
    {
        try
        {
            if (on) _autoStart.Enable(ExePath, Settings.StartMinimized); else _autoStart.Disable();
            AppLog.Info($"設定：開機自動啟動 = {on}｜{_autoStart.ReadCommand() ?? "（無）"}");
            return true;
        }
        catch (Exception ex)
        {
            AppLog.Info($"設定開機自動啟動失敗：{ex}");
            return false;
        }
    }

    public void SetStartMinimized(bool on)
    {
        Settings.StartMinimized = on;
        Save();
        AppLog.Info($"設定：啟動時縮到系統匣 = {on}");
        if (IsAutoStartEnabled) SetAutoStart(true); // 重寫 Run 指令（加上或拿掉 --tray）
    }

    /// <summary>exe 被搬走或設定改變時，修正 Run 裡的路徑與 --tray。</summary>
    private void RepairAutoStart()
    {
        try
        {
            if (_autoStart.Repair(ExePath, Settings.StartMinimized))
                AppLog.Info($"開機自動啟動：已修正為 {_autoStart.ReadCommand()}");
        }
        catch (Exception ex) { AppLog.Info($"檢查開機自動啟動失敗：{ex.Message}"); }
    }

    /// <summary>可以原地翻轉（輸出視窗可排除擷取）。開始鏡像前假設支援，第一張畫面後才確定。</summary>
    public bool InPlaceSupported => _lastExcludedFromCapture;
    public event Action? InPlaceSupportChanged;

    public void SetAutoFlipSlideShow(bool on)
    {
        Settings.AutoFlipSlideShow = on;
        Save();
        AppLog.Info($"設定：PowerPoint 放映時自動翻轉投影片 = {on}");
    }

    public void SetConfineCursor(bool on)
    {
        Settings.ConfineCursor = on;
        Save();
        AppLog.Info($"設定：鏡像中限制滑鼠 = {on}");
        UpdateCursorClip(); // 鏡像中切換立即生效（spec §5.3）
        UpdateViews();
    }

    public void SetFlip(FlipMode flip)
    {
        Settings.Flip = flip;
        Save();
        if (_session != null) _session.Flip = flip; // 鏡像中即時切換
        _vm.UpdateFlip(flip);
        _settingsWindow?.Refresh();
        UpdateViews();
    }

    private void UpdateViews()
    {
        string outName = _output?.ShortName ?? "讀稿機螢幕";
        var detail = _state != AppState.Mirroring ? MirrorDetail.Normal
            : _inPlace ? MirrorDetail.InPlace
            : _slideShowOnOutput ? MirrorDetail.SlideShowOnOutput : MirrorDetail.Normal;
        string? confinedTo = _cursor.IsEngaged && detail == MirrorDetail.Normal
            ? (_sessionSource?.FindIn(_displays)?.IsInternal == true ? "筆電螢幕" : "來源螢幕") : null;
        var view = StatusPresenter.Compute(_state, outName, Settings.Flip, _error, _cloned, detail, confinedTo);
        _vm.UpdateStatus(_state, view, detail);
        _vm.UpdateCloned(_cloned && _state == AppState.NoTeleprompter);
        _tray?.Update(_state, StatusPresenter.TrayTooltip(_state, outName, _cloned, detail), detail);
    }

    // =====================================================================
    // 快捷鍵
    // =====================================================================

    private void RegisterHotkey(bool showWarning)
    {
        var r = _hotkeys.Register(Settings.Hotkey);
        HotkeyFailed = r != HotkeyRegisterResult.Ok;
        AppLog.Info($"註冊快捷鍵 {Settings.Hotkey}：{r} (win32 {_hotkeys.LastWin32Error})");
        _vm.UpdateHotkey(Settings.Hotkey, HotkeyFailed);
    }

    public void SuspendHotkey() => _hotkeys.Unregister();

    public void ResumeHotkey() => RegisterHotkey(showWarning: false);

    /// <summary>設定頁改鍵：先試註冊，成功才存檔；失敗時恢復原本的組合鍵。</summary>
    public HotkeyRegisterResult TryChangeHotkey(HotkeyGesture gesture)
    {
        var r = _hotkeys.Register(gesture);
        AppLog.Info($"變更快捷鍵 {gesture}：{r}");
        if (r == HotkeyRegisterResult.Ok)
        {
            Settings.Hotkey = gesture;
            Save();
            HotkeyFailed = false;
            _vm.UpdateHotkey(gesture, false);
        }
        else
        {
            RegisterHotkey(showWarning: false);
        }
        return r;
    }

    // =====================================================================
    // 視窗與其他動作
    // =====================================================================

    public void ShowMainWindow()
    {
        if (!_main.IsVisible) _main.Show();
        if (_main.WindowState == WindowState.Minimized) _main.WindowState = WindowState.Normal;
        _main.Activate();
    }

    private void OnHiddenToTray()
    {
        if (Settings.TrayHintShown) return;
        _tray.Notify("讀稿機鏡像仍在系統匣執行", "可以從系統匣圖示開始／停止鏡像或結束程式。");
        Settings.TrayHintShown = true;
        Save();
    }

    public void OpenSettings(bool focusHotkey)
    {
        if (_settingsWindow == null)
        {
            _settingsWindow = new SettingsWindow(this);
            if (_main.IsVisible) _settingsWindow.Owner = _main;
            else _settingsWindow.WindowStartupLocation = WindowStartupLocation.CenterScreen;
            _settingsWindow.Closed += (_, _) => _settingsWindow = null;
            SystemThemeWatcher.Watch(_settingsWindow);
            _settingsWindow.Show();
        }
        else
        {
            _settingsWindow.Refresh();
            if (_settingsWindow.WindowState == WindowState.Minimized) _settingsWindow.WindowState = WindowState.Normal;
        }
        _settingsWindow.Activate();
        if (focusHotkey)
        {
            var w = _settingsWindow;
            w.Dispatcher.BeginInvoke(w.FocusHotkey, DispatcherPriority.Loaded);
        }
    }

    public void IdentifyDisplays() => IdentifyOverlay.ShowAll(_displays, _source?.Info, _output?.Info);

    public static void OpenDisplaySettings()
    {
        try { Process.Start(new ProcessStartInfo("ms-settings:display") { UseShellExecute = true }); }
        catch (Exception ex) { AppLog.Info($"開啟顯示設定失敗：{ex.Message}"); }
    }

    public void DismissFirstRunTip()
    {
        if (Settings.FirstRunTipDismissed) return;
        _vm.HideFirstRunTip();
        Settings.FirstRunTipDismissed = true;
        Save();
    }

    // =====================================================================
    // E3.2：同步顯示 → 延伸
    // =====================================================================

    public async void ExtendDisplays()
    {
        if (SimulateClone) { AppLog.Info("--simulate-clone：略過實際切換"); _tray.Notify("（模擬）已切換成延伸模式", "模擬模式不會真的切換螢幕。", onClick: ShowMainWindow); return; }
        if (!DisplayTopology.CanExtend() || DisplayTopology.Extend() is int err and not 0)
        {
            var box = new Wpf.Ui.Controls.MessageBox
            {
                Title = "無法自動切換",
                Content = "系統沒有接受切換。請按鍵盤 Win + P，選「延伸」。",
                CloseButtonText = "知道了",
                Owner = _main.IsVisible ? _main : null,
            };
            await box.ShowDialogAsync();
            return;
        }
        // 成功後 Windows 會送出 DisplaySettingsChanged → RefreshDisplays 自動變成「準備就緒」
        // spec v0.4 §5.7
        _tray.Notify("已切換成延伸模式", "現在可以按「開始鏡像」了。若要改回，按 Win + P 選「同步顯示」。", onClick: ShowMainWindow);
    }

    // =====================================================================
    // E3.2：PowerPoint 放映
    // =====================================================================

    private void CheckSlideShow()
    {
        var s = _session;
        if (s == null || _output == null || _state != AppState.Mirroring) return;
        s.ReassertTopmost();

        IReadOnlyList<SlideShowWindow> shows;
        try { shows = SlideShowDetector.Find(); }
        catch (Exception ex) { AppLog.Info($"偵測放映失敗：{ex.Message}"); return; }

        var advice = SlideShowDetector.Evaluate(shows, _output.Info.GdiName, _inPlace);
        switch (SlideShowDetector.Decide(advice, Settings.AutoFlipSlideShow, _lastExcludedFromCapture))
        {
            case SlideShowAction.AutoInPlace:
                var auto = shows.First(w => string.Equals(w.MonitorGdiName, _output.Info.GdiName, StringComparison.OrdinalIgnoreCase));
                AppLog.Info($"PowerPoint 放映出現在讀稿機螢幕 {auto.MonitorGdiName} → 自動原地翻轉");
                _inPlace = true;
                _slideShowOnOutput = false;
                StopMirror(); StartMirror();
                NotifyAutoInPlace(auto.Handle);
                break;
            case SlideShowAction.Prompt:
                var show = shows.First(w => string.Equals(w.MonitorGdiName, _output.Info.GdiName, StringComparison.OrdinalIgnoreCase));
                if (!_slideShowOnOutput) { _slideShowOnOutput = true; UpdateViews(); }
                if (_slideShowNotified != show.Handle)
                {
                    _slideShowNotified = show.Handle;
                    AppLog.Info($"PowerPoint 放映出現在讀稿機螢幕 {show.MonitorGdiName}");
                    _tray.Notify("讀稿機上看不到投影片",
                        _lastExcludedFromCapture ? "PowerPoint 放映在讀稿機上。點這裡用一鍵翻轉投影片。" : "PowerPoint 放映在讀稿機上。點這裡看處理方式。", warning: true,
                        onClick: () => { ShowMainWindow(); ShowSlideShowHelp(); });
                }
                break;
            case SlideShowAction.RestoreNormal:
                AppLog.Info("放映已離開讀稿機 → 恢復翻轉筆電畫面");
                _inPlace = false;
                StopMirror(); StartMirror();
                _tray.Notify("放映已結束", "已恢復成翻轉筆電畫面。", onClick: ShowMainWindow);
                break;
            default:
                if (_slideShowOnOutput) { _slideShowOnOutput = false; UpdateViews(); } // 放映離開讀稿機（或改用方法 B）→ 回到 W3
                break;
        }
    }

    /// <summary>D4.1：自動原地翻轉的系統匣通知，同一場放映（同一個視窗）只通知一次。</summary>
    private void NotifyAutoInPlace(IntPtr show)
    {
        if (_slideShowNotified == show) return;
        _slideShowNotified = show;
        _tray.Notify("已自動翻轉投影片", "讀稿機現在顯示翻轉後的投影片。放映結束後會自動恢復。", onClick: ShowMainWindow);
    }

    /// <summary>D4.1 第 5 點：開始鏡像時放映已經在讀稿機上 → 直接進原地翻轉，不經過 W3b。</summary>
    private void AutoInPlaceAtStart()
    {
        if (_inPlace || _output == null || !Settings.AutoFlipSlideShow || !_lastExcludedFromCapture) return;
        try
        {
            var show = SlideShowDetector.Find().FirstOrDefault(w => string.Equals(w.MonitorGdiName, _output.Info.GdiName, StringComparison.OrdinalIgnoreCase));
            if (show == null) return;
            AppLog.Info($"開始鏡像時 PowerPoint 放映已在讀稿機 {show.MonitorGdiName} → 自動原地翻轉");
            _inPlace = true;
            NotifyAutoInPlace(show.Handle);
        }
        catch (Exception ex) { AppLog.Info($"偵測放映失敗：{ex.Message}"); }
    }

    /// <summary>W3b 狀態卡〔其他方法〕／放映通知點擊：D-PPT 對話框（spec v0.4 §5.6）。</summary>
    public void ShowSlideShowHelp()
    {
        if (_dialogOpen) return;
        _dialogOpen = true;
        try
        {
            bool methodA = _lastExcludedFromCapture;
            var dlg = new SlideShowHelpDialog(methodA) { Owner = _main.IsVisible ? _main : null };
            if (dlg.ShowDialog() == true && methodA) StartInPlace();
        }
        finally
        {
            _dialogOpen = false;
            _main.FocusMainButton(); // D4 S2：對話框關閉後焦點還給主按鈕
        }
    }
    private bool _dialogOpen;

    /// <summary>方法 A：原地翻轉讀稿機上的投影片（W3b 卡片主要按鈕、D-PPT 主要按鈕）。</summary>
    public void StartInPlace()
    {
        if (_session == null || _inPlace || !_lastExcludedFromCapture) return;
        AppLog.Info("使用者選擇原地翻轉（翻轉讀稿機上的放映）");
        _inPlace = true;
        _slideShowOnOutput = false;
        StopMirror(); StartMirror();
    }

    public async void ShowErrorDetails()
    {
        string text = BuildDiagnostics();
        var box = new Wpf.Ui.Controls.MessageBox
        {
            Title = "詳細資訊",
            Content = new System.Windows.Controls.TextBox
            {
                Text = text, IsReadOnly = true, TextWrapping = TextWrapping.Wrap,
                VerticalScrollBarVisibility = System.Windows.Controls.ScrollBarVisibility.Auto, MaxHeight = 360, FontSize = 12,
            },
            PrimaryButtonText = "複製",
            CloseButtonText = "關閉",
            Owner = _main.IsVisible ? _main : null,
        };
        var result = await box.ShowDialogAsync();
        if (result == Wpf.Ui.Controls.MessageBoxResult.Primary) Clipboard.SetText(text);
    }

    /// <summary>E4.2：開發者名稱，來源是 Directory.Build.props 的 &lt;Company&gt;。</summary>
    public static string Developer { get; } =
        System.Reflection.CustomAttributeExtensions.GetCustomAttribute<System.Reflection.AssemblyCompanyAttribute>(typeof(AppController).Assembly)?.Company ?? "SJ Jason Liu";

    public string BuildDiagnostics()
    {
        var sb = new StringBuilder();
        sb.AppendLine($"讀稿機鏡像 {typeof(AppController).Assembly.GetName().Version}");
        sb.AppendLine($"開發者: {Developer}");
        sb.AppendLine($"OS: {Environment.OSVersion}｜行程 {System.Runtime.InteropServices.RuntimeInformation.ProcessArchitecture} / 系統 {System.Runtime.InteropServices.RuntimeInformation.OSArchitecture}{(System.Runtime.InteropServices.RuntimeInformation.ProcessArchitecture != System.Runtime.InteropServices.RuntimeInformation.OSArchitecture ? "（模擬執行，建議改用 ARM64 版）" : "")}");
        sb.AppendLine($"狀態: {_state} 錯誤: {_error}");
        if (!string.IsNullOrEmpty(_errorDetail)) sb.AppendLine($"錯誤細節: {_errorDetail}");
        sb.AppendLine($"快捷鍵: {Settings.Hotkey} {(HotkeyFailed ? $"(註冊失敗 win32 {_hotkeys.LastWin32Error})" : "(已註冊)")}");
        sb.AppendLine($"翻轉: {Settings.Flip}{(_inPlace ? "（原地翻轉：讀稿機上的放映）" : "")}");
        sb.AppendLine($"同步顯示: {(_cloned ? DisplayTopology.CloneDescription(_displays) : "否")}");
        sb.AppendLine($"輸出畫面: {ScaleModeText.Long(Settings.Scale)}｜對齊 {Settings.Align}");
        sb.AppendLine($"開機自動啟動: {(IsAutoStartEnabled ? $"開（{_autoStart.ReadCommand()}）" : "關")}｜縮到系統匣 {(Settings.StartMinimized ? "開" : "關")}");
        sb.AppendLine($"PowerPoint 放映: 自動翻轉{(Settings.AutoFlipSlideShow ? "開" : "關")}｜排除擷取={_lastExcludedFromCapture}");
        sb.AppendLine($"游標限制: 設定{(Settings.ConfineCursor ? "開" : "關")}｜{(_cursor.Target is { } ct ? $"已套用 {ct}，重新套用 {_cursor.ReapplyCount} 次，前景監看{(_foregroundWatch?.IsActive == true ? "有效" : "無效")}" : "未套用")}");
        sb.AppendLine($"擷取方式設定: {CapturePreference}");
        if (_lastCaptureInfo != null) sb.AppendLine($"擷取來源: {_lastCaptureInfo}");
        if (_stats is { } st)
        {
            sb.AppendLine($"最近 1 秒: {st.Fps:F1} fps，上屏延遲 平均 {st.LatencyAvgMs:F1}ms / p95 {st.LatencyP95Ms:F1}ms（n={st.LatencySamples}；桌面靜止時沒有新畫面，fps 低屬正常）");
            sb.AppendLine($"送出節流: 讀稿機 {st.RefreshHz}Hz，最近 1 秒合併 {st.CoalescedPerSec:F0} 次更新");
        }
        if (_lastCaptureInfo?.StartsWith("Windows.Graphics.Capture") == true)
            sb.AppendLine("  註：上屏延遲以擷取 API 的時間戳起算；WGC 時間戳比 DDA 晚約一幀，數值會偏低，不能直接跟 DDA 比（端到端比較見 E3 報告）");
        sb.AppendLine($"來源: {_source?.Label}  輸出: {_output?.Label}");
        sb.AppendLine("螢幕:");
        foreach (var d in _displays)
            sb.AppendLine($"  {d.GdiName} {d.Bounds} 主={d.IsPrimary} 內建={d.IsInternal} 名稱='{d.FriendlyName}' EDID={d.EdidManufacturerId:X4}:{d.EdidProductCodeId:X4} 目標數={d.TargetCount} 路徑={d.DevicePath}");
        sb.AppendLine($"設定檔: {_store.FilePath}");
        sb.AppendLine($"日誌: {AppLog.FilePath}");
        return sb.ToString();
    }

    private void Save()
    {
        try { _store.Save(Settings); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { AppLog.Info($"設定儲存失敗：{ex.Message}"); }
    }

    private static void ApplySystemTheme()
    {
        using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
        bool light = key?.GetValue("AppsUseLightTheme") is not int v || v == 1;
        var theme = light ? ApplicationTheme.Light : ApplicationTheme.Dark;
        if (ApplicationThemeManager.GetAppTheme() != theme)
            ApplicationThemeManager.Apply(theme, Wpf.Ui.Controls.WindowBackdropType.Mica, true);
    }
}
