using System.Collections.ObjectModel;
using System.Windows.Input;
using LaptopMirroring.Core.Hotkeys;
using LaptopMirroring.Core.Presentation;
using LaptopMirroring.Core.Rendering;
using Wpf.Ui.Controls;

namespace LaptopMirroring.App.ViewModels;

/// <summary>主視窗（W1–W4）的狀態。由 AppController 推送更新，UI 操作再回呼 AppController。</summary>
public sealed class MainViewModel : ObservableObject
{
    private readonly AppController _app;
    private bool _syncing;

    public MainViewModel(AppController app)
    {
        _app = app;
        ToggleMirrorCommand = new RelayCommand(_app.ToggleMirror);
        IdentifyCommand = new RelayCommand(_app.IdentifyDisplays);
        OpenSettingsCommand = new RelayCommand(() => _app.OpenSettings(focusHotkey: false));
        ChangeHotkeyCommand = new RelayCommand(() => _app.OpenSettings(focusHotkey: true));
        OpenDisplaySettingsCommand = new RelayCommand(AppController.OpenDisplaySettings);
        RetryCommand = new RelayCommand(_app.StartMirror);
        ShowDetailsCommand = new RelayCommand(_app.ShowErrorDetails);
        SetFlipCommand = new RelayCommand(p => { if (p is FlipMode f) _app.SetFlip(f); });
        DismissFirstRunTipCommand = new RelayCommand(_app.DismissFirstRunTip);
        ExtendDisplaysCommand = new RelayCommand(_app.ExtendDisplays);
        SlideShowHelpCommand = new RelayCommand(_app.ShowSlideShowHelp);
        FlipSlidesInPlaceCommand = new RelayCommand(_app.StartInPlace);
    }

    public ICommand ExtendDisplaysCommand { get; }
    public ICommand SlideShowHelpCommand { get; }
    public ICommand FlipSlidesInPlaceCommand { get; }

    // ---- 鏡像中細分狀態（W3b / W3c）----
    private MirrorDetail _detail;
    public MirrorDetail Detail
    {
        get => _detail;
        private set
        {
            if (!Set(ref _detail, value)) return;
            Raise(nameof(ShowSlideShowButtons)); Raise(nameof(IsInPlace)); RaiseDiagram();
        }
    }
    /// <summary>W3b：狀態卡內〔翻轉讀稿機上的投影片〕〔其他方法〕。</summary>
    public bool ShowSlideShowButtons => State == AppState.Mirroring && Detail == MirrorDetail.SlideShowOnOutput;
    public bool IsInPlace => State == AppState.Mirroring && Detail == MirrorDetail.InPlace;

    private bool _inPlaceSupported = true;
    /// <summary>D4.1：輸出視窗可排除擷取（可原地翻轉）。不支援時 W3b 只有〔其他方法〕。</summary>
    public bool InPlaceSupported
    {
        get => _inPlaceSupported;
        private set => Set(ref _inPlaceSupported, value);
    }
    public void UpdateInPlaceSupported(bool supported) => InPlaceSupported = supported;

    // ---- E3.2 ----
    private bool _isCloned;
    /// <summary>同步顯示中（且沒有可用的讀稿機）：狀態卡顯示「切換成延伸」。</summary>
    public bool IsCloned
    {
        get => _isCloned;
        private set { if (Set(ref _isCloned, value)) { RaiseDiagram(); RaiseHints(); } }
    }
    public void UpdateCloned(bool cloned) => IsCloned = cloned;

    public ICommand ToggleMirrorCommand { get; }
    public ICommand IdentifyCommand { get; }
    public ICommand OpenSettingsCommand { get; }
    public ICommand ChangeHotkeyCommand { get; }
    public ICommand OpenDisplaySettingsCommand { get; }
    public ICommand RetryCommand { get; }
    public ICommand ShowDetailsCommand { get; }
    public ICommand SetFlipCommand { get; }
    public ICommand DismissFirstRunTipCommand { get; }

    public FlipMode[] FlipModes { get; } = [FlipMode.Horizontal, FlipMode.Vertical, FlipMode.Both];

    // ---- 狀態列 ----
    private AppState _state;
    public AppState State
    {
        get => _state;
        private set
        {
            if (!Set(ref _state, value)) return;
            Raise(nameof(IsMirroring)); Raise(nameof(IsStarting)); Raise(nameof(IsBusy));
            Raise(nameof(ShowDisplaySettingsButton)); Raise(nameof(ShowErrorButtons));
            Raise(nameof(CanEditDisplays)); Raise(nameof(IsMainButtonEnabled));
            Raise(nameof(MainButtonText)); Raise(nameof(MainButtonIcon)); Raise(nameof(MainButtonAppearance));
            Raise(nameof(DisplayLockTooltip)); Raise(nameof(OutputOutline));
            Raise(nameof(ShowSlideShowButtons)); Raise(nameof(IsInPlace)); Raise(nameof(ShowFirstRunTip)); Raise(nameof(IsCompact));
            RaiseDiagram();
        }
    }

    private string _statusTitle = "";
    public string StatusTitle { get => _statusTitle; private set => Set(ref _statusTitle, value); }
    private string _statusMessage = "";
    public string StatusMessage { get => _statusMessage; private set => Set(ref _statusMessage, value); }
    private string _statusExtra = "";
    /// <summary>鏡像中額外一行（E4：「滑鼠已限制在筆電螢幕」）。</summary>
    public string StatusExtra { get => _statusExtra; set => Set(ref _statusExtra, value); }

    private StatusTone _tone;
    public StatusTone Tone
    {
        get => _tone;
        private set { if (Set(ref _tone, value)) { Raise(nameof(StatusIcon)); Raise(nameof(IsStatusIconFilled)); Raise(nameof(IsCompact)); } }
    }

    /// <summary>
    /// D3 M3：狀態卡有按鈕列（警示／錯誤）時，示意圖縮到 64 高，四種狀態都不出現捲軸。
    /// </summary>
    public bool IsCompact => State is AppState.NoTeleprompter or AppState.Error;

    /// <summary>狀態圖示（design/tokens.md §5）。</summary>
    public SymbolRegular StatusIcon => Tone switch
    {
        StatusTone.Success => SymbolRegular.CheckmarkCircle24,
        StatusTone.Warning => SymbolRegular.Warning24,
        StatusTone.Error => SymbolRegular.ErrorCircle24,
        _ => SymbolRegular.Record24,
    };
    public bool IsStatusIconFilled => Tone != StatusTone.Neutral;

    /// <summary>示意圖輸出端描邊：Ready（虛線強調色）/ Live（鏡像中實線綠）/ Off（未連接、中斷）。</summary>
    public string OutputOutline => State switch
    {
        AppState.Mirroring or AppState.Starting => "Live",
        AppState.NoTeleprompter => "Off",
        AppState.Error when !HasOutput => "Off",
        _ => SelectedOutput == null ? "Off" : "Ready",
    };

    public bool IsMirroring => State == AppState.Mirroring;
    public bool IsStarting => State == AppState.Starting;
    public bool IsBusy => State is AppState.Mirroring or AppState.Starting;
    public bool ShowDisplaySettingsButton => State == AppState.NoTeleprompter;
    public bool ShowErrorButtons => State == AppState.Error;
    public bool CanEditDisplays => State is AppState.Ready or AppState.Error;
    public string? DisplayLockTooltip => IsBusy ? "停止後才能更改" : null;

    // ---- 主按鈕 ----
    public bool IsMainButtonEnabled => State is AppState.Ready or AppState.Mirroring or AppState.Error;
    public string MainButtonText => State switch
    {
        AppState.Mirroring => "停止鏡像",
        AppState.Starting => "正在開始…",
        _ => "開始鏡像",
    };
    public SymbolRegular MainButtonIcon => State == AppState.Mirroring ? SymbolRegular.Stop24 : SymbolRegular.Play24;
    public ControlAppearance MainButtonAppearance => State == AppState.Mirroring ? ControlAppearance.Secondary : ControlAppearance.Primary;

    // ---- 螢幕選擇 ----
    public ObservableCollection<DisplayItem> Sources { get; } = new();
    public ObservableCollection<DisplayItem> Outputs { get; } = new();

    private DisplayItem? _selectedSource;
    public DisplayItem? SelectedSource
    {
        get => _selectedSource;
        set { if (Set(ref _selectedSource, value) && !_syncing && value != null) _app.SelectSource(value.Info); }
    }

    private DisplayItem? _selectedOutput;
    public DisplayItem? SelectedOutput
    {
        get => _selectedOutput;
        set { if (Set(ref _selectedOutput, value) && !_syncing && value != null) _app.SelectOutput(value.Info); }
    }

    // 螢幕配置示意（依實際長寬比縮放）
    private double _srcW = 96, _srcH = 54, _outW = 96, _outH = 54;
    public double SourceRectWidth { get => _srcW; private set => Set(ref _srcW, value); }
    public double SourceRectHeight { get => _srcH; private set => Set(ref _srcH, value); }
    public double OutputRectWidth { get => _outW; private set => Set(ref _outW, value); }
    public double OutputRectHeight { get => _outH; private set => Set(ref _outH, value); }
    private string _sourceDiagramNumber = "1";
    public string SourceDiagramNumber { get => _sourceDiagramNumber; private set => Set(ref _sourceDiagramNumber, value); }
    private string _sourceDiagramLabel = "筆電";
    public string SourceDiagramLabel { get => _sourceDiagramLabel; private set => Set(ref _sourceDiagramLabel, value); }
    private string _outputDiagramNumber = "2";
    public string OutputDiagramNumber { get => _outputDiagramNumber; private set => Set(ref _outputDiagramNumber, value); }
    public bool HasOutput => SelectedOutput != null;
    /// <summary>W2b：沒有可用的輸出螢幕時，下拉選單顯示「沒有可用的螢幕」。</summary>
    public bool HasNoOutputChoices => Outputs.Count == 0;

    // 示意圖文字（spec §5.1、v0.4 W2b/W3c）
    public string SourceDiagramText => IsInPlace ? "投影片" : SourceDiagramLabel;
    public string SourceDiagramNumberText => IsInPlace ? OutputDiagramNumber : SourceDiagramNumber;
    public string OutputDiagramNumberText => IsCloned ? "=" : OutputDiagramNumber;
    public string OutputDiagramText => IsCloned ? "同步顯示" : "讀稿機";
    /// <summary>中間圓鈕：Ready「翻轉」（強調色）／鏡像中「翻轉中」（成功色）／原地「原地翻轉」／同步顯示「同步中」（停用色）。</summary>
    public string FlipBadgeText => IsCloned ? "同步中" : IsInPlace ? "原地翻轉" : State == AppState.Mirroring ? "翻轉中" : "翻轉";
    public string FlipBadgeTone => IsCloned ? "Off" : State == AppState.Mirroring ? "Live" : "Ready";

    private void RaiseDiagram()
    {
        Raise(nameof(SourceDiagramText)); Raise(nameof(SourceDiagramNumberText));
        Raise(nameof(OutputDiagramNumberText)); Raise(nameof(OutputDiagramText));
        Raise(nameof(FlipBadgeText)); Raise(nameof(FlipBadgeTone));
    }

    // ---- 快捷鍵 ----
    private IReadOnlyList<string> _hotkeyKeys = HotkeyGesture.Default.Keys;
    public IReadOnlyList<string> HotkeyKeys { get => _hotkeyKeys; private set => Set(ref _hotkeyKeys, value); }
    private bool _hotkeyFailed;
    public bool HotkeyFailed
    {
        get => _hotkeyFailed;
        private set { if (Set(ref _hotkeyFailed, value)) { Raise(nameof(HotkeyOk)); RaiseHints(); } }
    }
    public bool HotkeyOk => !HotkeyFailed;

    // 主按鈕下方提示列：三選一（同步顯示 > 快捷鍵失敗 > 快捷鍵）
    public bool ShowWinPHint => IsCloned;
    public bool ShowHotkeyFailedHint => !IsCloned && HotkeyFailed;
    public bool ShowHotkeyHint => !IsCloned && !HotkeyFailed;
    private void RaiseHints() { Raise(nameof(ShowWinPHint)); Raise(nameof(ShowHotkeyFailedHint)); Raise(nameof(ShowHotkeyHint)); }

    // ---- 首次啟動提示（W5 泡泡）----
    private bool _firstRunTipOpen;
    public bool FirstRunTipOpen
    {
        get => _firstRunTipOpen;
        set
        {
            bool wasOpen = _firstRunTipOpen;
            if (Set(ref _firstRunTipOpen, value))
            {
                Raise(nameof(ShowFirstRunTip));
                if (wasOpen && !value && !_syncing) _app.DismissFirstRunTip();
            }
        }
    }

    /// <summary>D3 S1：鏡像中、未偵測到讀稿機時隱藏首次提示。</summary>
    public bool ShowFirstRunTip => FirstRunTipOpen && State is AppState.Ready or AppState.Error;

    /// <summary>不視為「使用者關閉」的程式端關閉（例如拔掉螢幕）。</summary>
    public void HideFirstRunTip() { _syncing = true; FirstRunTipOpen = false; _syncing = false; }

    // ---- 頁尾 ----
    private FlipMode _flip;
    public FlipMode Flip { get => _flip; private set { if (Set(ref _flip, value)) Raise(nameof(FlipText)); } }
    public string FlipText => $"翻轉：{FlipModeText.Short(Flip)}";

    // ===== 由 AppController 呼叫 =====

    public void UpdateStatus(AppState state, StatusView view, MirrorDetail detail = MirrorDetail.Normal)
    {
        State = state;
        Detail = detail;
        StatusTitle = view.Title;
        StatusMessage = view.Message;
        Tone = view.Tone;
    }

    public void UpdateDisplays(IReadOnlyList<DisplayItem> sources, DisplayItem? source, IReadOnlyList<DisplayItem> outputs, DisplayItem? output)
    {
        _syncing = true;
        try
        {
            Replace(Sources, sources);
            Replace(Outputs, outputs);
            SelectedSource = source;
            SelectedOutput = output;
        }
        finally { _syncing = false; }

        (SourceRectWidth, SourceRectHeight) = DiagramSize(source);
        (OutputRectWidth, OutputRectHeight) = DiagramSize(output);
        SourceDiagramNumber = source == null ? "—" : source.Info.Number.ToString();
        SourceDiagramLabel = source == null ? "" : source.Info.IsInternal ? "筆電" : "來源";
        OutputDiagramNumber = output == null ? "—" : output.Info.Number.ToString();
        Raise(nameof(HasOutput)); Raise(nameof(OutputOutline)); Raise(nameof(HasNoOutputChoices));
        RaiseDiagram();
    }

    public void UpdateHotkey(HotkeyGesture gesture, bool failed)
    {
        HotkeyKeys = gesture.Keys;
        HotkeyFailed = failed;
    }

    public void UpdateFlip(FlipMode flip) => Flip = flip;

    private static void Replace(ObservableCollection<DisplayItem> target, IReadOnlyList<DisplayItem> items)
    {
        target.Clear();
        foreach (var i in items) target.Add(i);
    }

    /// <summary>示意圖矩形尺寸：最大 120×64，依螢幕長寬比縮放。</summary>
    internal static (double w, double h) DiagramSize(DisplayItem? item)
    {
        const double maxW = 120, maxH = 64;
        if (item == null) return (96, 54);
        double aspect = item.Info.Bounds.Width / (double)Math.Max(1, item.Info.Bounds.Height);
        return aspect >= maxW / maxH ? (maxW, Math.Round(maxW / aspect)) : (Math.Round(maxH * aspect), maxH);
    }
}
