using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using LaptopMirroring.Core.Hotkeys;
using LaptopMirroring.Core.Rendering;
using Wpf.Ui.Controls;

namespace LaptopMirroring.App.Views;

public partial class SettingsWindow : FluentWindow
{
    private readonly AppController _app;
    private bool _recording;
    private bool _loading;

    public SettingsWindow(AppController app)
    {
        InitializeComponent();
        TitleBarIcon.Apply(TitleIcon, this);
        _app = app;
        VersionText.Text = $"版本 {typeof(SettingsWindow).Assembly.GetName().Version?.ToString(3)}";
        DeveloperText.Text = $"開發者：{AppController.Developer}";
        Refresh();
        Closed += (_, _) => { if (_recording) CancelRecording(); };
    }

    /// <summary>從目前設定重新整理畫面（翻轉模式可能從系統匣改變）。</summary>
    public void Refresh()
    {
        _loading = true;
        var flip = _app.Settings.Flip;
        FlipH.IsChecked = flip == FlipMode.Horizontal;
        FlipV.IsChecked = flip == FlipMode.Vertical;
        FlipHV.IsChecked = flip == FlipMode.Both;
        ConfineCursorSwitch.IsChecked = _app.Settings.ConfineCursor;
        AutoFlipSlideShowSwitch.IsChecked = _app.Settings.AutoFlipSlideShow;
        UpdateAutoFlipCard();
        _app.InPlaceSupportChanged += UpdateAutoFlipCard;
        Closed += (_, _) => _app.InPlaceSupportChanged -= UpdateAutoFlipCard;
        ScaleCombo.SelectedItem = ScaleCombo.Items.Cast<ComboBoxItem>().First(i => (string)i.Tag == _app.Settings.Scale.ToString());
        foreach (var rb in AlignGrid.Children.OfType<RadioButton>())
            rb.IsChecked = (string)rb.Tag == _app.Settings.Align.ToString();
        bool auto = _app.IsAutoStartEnabled;
        AutoStartSwitch.IsChecked = auto;
        StartMinimizedSwitch.IsChecked = _app.Settings.StartMinimized;
        _loading = false;
        UpdateOutputControls();
        UpdateStartMinimizedEnabled();
        ShowHotkey(_app.Settings.Hotkey);
        if (_app.HotkeyFailed) ShowHotkeyError("此組合鍵已被其他程式使用，請換一組");
    }

    public void FocusHotkey()
    {
        HotkeyRecorder.Focus();
        HotkeyRecorder.BringIntoView();
    }

    private void Flip_Checked(object sender, RoutedEventArgs e)
    {
        if (_loading || sender is not RadioButton rb || rb.Tag is not string tag) return;
        _app.SetFlip(Enum.Parse<FlipMode>(tag));
    }

    // ---- 輸出畫面（R9）----

    private void Scale_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (_loading || ScaleCombo.SelectedItem is not ComboBoxItem { Tag: string tag }) return;
        _app.SetScale(Enum.Parse<ScaleMode>(tag));
        UpdateOutputControls();
    }

    private void Align_Checked(object sender, RoutedEventArgs e)
    {
        if (_loading || sender is not RadioButton { Tag: string tag }) return;
        _app.SetAlign(Enum.Parse<OutputAlign>(tag));
        UpdateOutputControls();
    }

    /// <summary>九宮格只在非「延展填滿」時可用（spec §5.3）；預覽隨兩項設定即時更新。</summary>
    private void UpdateOutputControls()
    {
        var mode = _app.Settings.Scale;
        AlignGrid.IsEnabled = mode != ScaleMode.Stretch;
        AlignHint.Text = mode == ScaleMode.Stretch ? "延展填滿時畫面占滿整個讀稿機，不需要對齊" : "畫面和讀稿機大小不同時要靠哪邊（以讀稿機玻璃上看到的方向為準）"; // D7 文案

        var (src, dst) = _app.PreviewDisplays;
        // 沒有選到螢幕時用常見組合示意：筆電 16:10、讀稿機 4:3
        double sw = src?.Width ?? 1920, sh = src?.Height ?? 1200;
        double dw = dst?.Width ?? 1024, dh = dst?.Height ?? 768;
        // 外框依讀稿機長寬比，最大 128 × 72
        double k = Math.Min(128 / dw, 72 / dh);
        PreviewFrame.Width = dw * k + 4; PreviewFrame.Height = dh * k + 4;
        // 預覽是「從讀稿機玻璃看到的方向」，所以不套用翻轉
        var (x, y, w, h) = OutputLayout.Compute(mode, _app.Settings.Align, flipH: false, flipV: false,
            (float)sw, (float)sh, (float)dw, (float)dh);
        Canvas.SetLeft(PreviewImage, x * k); Canvas.SetTop(PreviewImage, y * k);
        PreviewImage.Width = Math.Max(1, w * k); PreviewImage.Height = Math.Max(1, h * k);
        // D7：標明預覽是「玻璃上看到的樣子」（對齊方向以此為準）
        PreviewCaption.Text = "玻璃上看到的樣子" + Environment.NewLine + (dst == null ? "讀稿機（示意）" : $"讀稿機 {dst.Value.Width}×{dst.Value.Height}");
    }

    // ---- 一般（R8）----

    private void AutoStart_Changed(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        bool want = AutoStartSwitch.IsChecked == true;
        bool ok = _app.SetAutoStart(want);
        AutoStartError.Visibility = ok ? Visibility.Collapsed : Visibility.Visible;
        if (!ok) { _loading = true; AutoStartSwitch.IsChecked = !want; _loading = false; }
        UpdateStartMinimizedEnabled();
    }

    private void StartMinimized_Changed(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        _app.SetStartMinimized(StartMinimizedSwitch.IsChecked == true);
    }

    /// <summary>「啟動時縮到系統匣」只在「開機時自動啟動」開啟時可用（spec §5.3）。</summary>
    private void UpdateStartMinimizedEnabled()
    {
        bool on = AutoStartSwitch.IsChecked == true;
        StartMinimizedSwitch.IsEnabled = on;
        StartMinimizedText.Opacity = on ? 1 : 0.5;
    }

    /// <summary>D4.1：不支援排除擷取時卡片停用、說明改寫。</summary>
    private void UpdateAutoFlipCard()
    {
        bool ok = _app.InPlaceSupported;
        AutoFlipCard.IsEnabled = ok;
        AutoFlipCard.Opacity = ok ? 1 : 0.6;
        AutoFlipHint.Text = ok ? "放映跑到讀稿機上時，自動改成翻轉投影片；放映結束後恢復。"
                               : "這台電腦的 Windows 版本不支援，請在 PowerPoint 把放映換到筆電。";
    }

    private void AutoFlipSlideShow_Changed(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        _app.SetAutoFlipSlideShow(AutoFlipSlideShowSwitch.IsChecked == true);
    }

    private void ConfineCursor_Changed(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        _app.SetConfineCursor(ConfineCursorSwitch.IsChecked == true);
    }

    // ---- 快捷鍵錄製 ----

    private void HotkeyRecorder_Click(object sender, RoutedEventArgs e)
    {
        if (_recording) return;
        _recording = true;
        _app.SuspendHotkey(); // 錄製時暫停全域熱鍵，否則按下目前的組合鍵會被系統攔走
        RecordingText.Visibility = Visibility.Visible;
        HotkeyKeycaps.Visibility = Visibility.Collapsed;
        HideHotkeyError();
        HotkeyRecorder.Focus();
    }

    private void HotkeyRecorder_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (!_recording) return;
        e.Handled = true;
        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        if (key == Key.Escape && Keyboard.Modifiers == ModifierKeys.None) { CancelRecording(); return; }
        if (key is Key.LeftCtrl or Key.RightCtrl or Key.LeftAlt or Key.RightAlt or Key.LeftShift or Key.RightShift
            or Key.LWin or Key.RWin or Key.None or Key.ImeProcessed or Key.DeadCharProcessed)
            return; // 等使用者按下主鍵

        var mods = HotkeyModifiers.None;
        var m = Keyboard.Modifiers;
        if (m.HasFlag(ModifierKeys.Control)) mods |= HotkeyModifiers.Control;
        if (m.HasFlag(ModifierKeys.Alt)) mods |= HotkeyModifiers.Alt;
        if (m.HasFlag(ModifierKeys.Shift)) mods |= HotkeyModifiers.Shift;
        if (Keyboard.IsKeyDown(Key.LWin) || Keyboard.IsKeyDown(Key.RWin)) mods |= HotkeyModifiers.Win;
        var gesture = new HotkeyGesture(mods, (uint)KeyInterop.VirtualKeyFromKey(key));

        if (!gesture.IsValid)
        {
            ShowHotkeyError("須包含 Ctrl、Alt 或 Win 至少一個，請再按一次");
            return;
        }
        FinishRecording(gesture);
    }

    private void HotkeyRecorder_LostFocus(object sender, KeyboardFocusChangedEventArgs e)
    {
        if (_recording) CancelRecording();
    }

    private void FinishRecording(HotkeyGesture gesture)
    {
        _recording = false;
        var result = _app.TryChangeHotkey(gesture);
        RecordingText.Visibility = Visibility.Collapsed;
        HotkeyKeycaps.Visibility = Visibility.Visible;
        if (result == HotkeyRegisterResult.Ok)
        {
            ShowHotkey(gesture);
            HideHotkeyError();
        }
        else
        {
            ShowHotkey(_app.Settings.Hotkey);
            ShowHotkeyError(result == HotkeyRegisterResult.AlreadyRegistered
                ? $"{gesture} 已被其他程式使用，請換一組"
                : $"無法註冊 {gesture}，請換一組");
        }
    }

    private void CancelRecording()
    {
        _recording = false;
        RecordingText.Visibility = Visibility.Collapsed;
        HotkeyKeycaps.Visibility = Visibility.Visible;
        _app.ResumeHotkey();
        ShowHotkey(_app.Settings.Hotkey);
    }

    private void HotkeyReset_Click(object sender, RoutedEventArgs e)
    {
        if (_recording) { _recording = false; RecordingText.Visibility = Visibility.Collapsed; HotkeyKeycaps.Visibility = Visibility.Visible; }
        FinishRecording(HotkeyGesture.Default);
    }

    private void ShowHotkey(HotkeyGesture g) => HotkeyKeycaps.ItemsSource = g.Keys;
    private void ShowHotkeyError(string text) { HotkeyError.Text = text; HotkeyError.Visibility = Visibility.Visible; }
    private void HideHotkeyError() => HotkeyError.Visibility = Visibility.Collapsed;

    private void CopyDiagnostics_Click(object sender, RoutedEventArgs e)
    {
        Clipboard.SetText(_app.BuildDiagnostics());
        if (sender is Wpf.Ui.Controls.Button b) b.Content = "已複製";
    }
}
