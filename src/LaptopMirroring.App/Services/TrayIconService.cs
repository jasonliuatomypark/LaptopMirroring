using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Interop;
using System.Runtime.InteropServices;
using LaptopMirroring.Core.Presentation;
using LaptopMirroring.Core.Rendering;
using WinForms = System.Windows.Forms;

namespace LaptopMirroring.App.Services;

/// <summary>系統匣（W6）：WinForms NotifyIcon 負責圖示/Tooltip/通知，選單用 WPF-UI 樣式的 WPF ContextMenu。</summary>
public sealed class TrayIconService : IDisposable
{
    [DllImport("user32.dll")] private static extern bool SetForegroundWindow(IntPtr hWnd);

    private readonly AppController _app;
    private readonly WinForms.NotifyIcon _icon;
    private System.Drawing.Icon? _current;
    private string _iconKey = "";
    private Action? _balloonAction;
    private ContextMenu? _menu;

    public TrayIconService(AppController app)
    {
        _app = app;
        _icon = new WinForms.NotifyIcon { Visible = false, Text = "讀稿機鏡像" };
        _icon.MouseUp += OnMouseUp;
        // spec v0.4 §5.7：點通知執行對應動作（例如開主視窗＋D-PPT）
        _icon.BalloonTipClicked += (_, _) => { var a = _balloonAction; _balloonAction = null; a?.Invoke(); };
        _icon.BalloonTipClosed += (_, _) => _balloonAction = null;
    }

    public void Show() => _icon.Visible = true;

    private AppState _state;
    private MirrorDetail _detail;

    public void Update(AppState state, string tooltip, MirrorDetail detail = MirrorDetail.Normal)
    {
        _state = state; _detail = detail;
        string key = IconName(state, detail) + "|" + (TaskbarIsLight() ? "light" : "dark");
        if (key != _iconKey)
        {
            _iconKey = key;
            var old = _current;
            _current = LoadIcon(IconName(state, detail));
            _icon.Icon = _current;
            old?.Dispose();
        }
        _icon.Text = tooltip.Length > 127 ? tooltip[..127] : tooltip;
    }

    /// <summary>工作列亮/暗色改變時重畫圖示。</summary>
    public void RefreshTheme()
    {
        _iconKey = "";
        Update(_state, _icon.Text, _detail);
    }

    /// <summary>W3b（放映在讀稿機上）綠點改黃色小三角。</summary>
    private static string IconName(AppState state, MirrorDetail detail) => state switch
    {
        AppState.Mirroring when detail == MirrorDetail.SlideShowOnOutput => "warning",
        AppState.Mirroring or AppState.Starting => "mirroring",
        AppState.NoTeleprompter => "warning",
        AppState.Error => "error",
        _ => "idle",
    };

    /// <summary>
    /// 載入 Designer D2 的系統匣圖示（design/assets/tray）：淺色工作列用 light（深色圖示），深色工作列用 dark（白色圖示）。
    /// </summary>
    private static System.Drawing.Icon LoadIcon(string name)
    {
        string theme = TaskbarIsLight() ? "light" : "dark";
        var uri = new Uri($"pack://application:,,,/Assets/tray/{theme}/tray-{name}.ico");
        using var stream = Application.GetResourceStream(uri)!.Stream;
        return new System.Drawing.Icon(stream, WinForms.SystemInformation.SmallIconSize);
    }

    internal static bool TaskbarIsLight()
    {
        using var key = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
        return key?.GetValue("SystemUsesLightTheme") is int v && v == 1;
    }

    /// <summary>Windows 通知（W8）。Win10/11 會以 Toast 呈現。</summary>
    public void Notify(string title, string text, bool warning = false, Action? onClick = null)
    {
        _balloonAction = onClick;
        _icon.ShowBalloonTip(5000, title, text, warning ? WinForms.ToolTipIcon.Warning : WinForms.ToolTipIcon.Info);
    }

    private void OnMouseUp(object? sender, WinForms.MouseEventArgs e)
    {
        if (e.Button == WinForms.MouseButtons.Left) _app.ShowMainWindow();
        else if (e.Button == WinForms.MouseButtons.Right) ShowMenu();
    }

    private void ShowMenu()
    {
        if (_menu != null) _menu.IsOpen = false;
        _menu = BuildMenu();
        _menu.Placement = PlacementMode.MousePoint;
        _menu.Opened += (_, _) =>
        {
            // 讓選單取得前景，點選單外面時才會自動關閉
            if (PresentationSource.FromVisual(_menu) is HwndSource src) SetForegroundWindow(src.Handle);
        };
        _menu.IsOpen = true;
    }

    private ContextMenu BuildMenu()
    {
        var s = _app.ViewState;
        var menu = new ContextMenu();
        // D3 S5：狀態標題不用停用色（淺色主題下太淡），改次要文字色、不可點
        menu.Items.Add(new MenuItem
        {
            Header = StatusPresenter.TrayHeader(s.State, s.Detail), IsHitTestVisible = false, Focusable = false, FontWeight = FontWeights.SemiBold,
            Foreground = (System.Windows.Media.Brush)Application.Current.FindResource("TextFillColorSecondaryBrush"),
        });
        menu.Items.Add(new Separator());

        var toggle = new MenuItem
        {
            Header = s.State == AppState.Mirroring ? "■ 停止鏡像" : "▶ 開始鏡像",
            InputGestureText = _app.HotkeyFailed ? "" : _app.Settings.Hotkey.ToCompactString(),
            IsEnabled = s.State is AppState.Ready or AppState.Mirroring or AppState.Error,
        };
        toggle.Click += (_, _) => _app.ToggleMirror();
        menu.Items.Add(toggle);

        var outputs = new MenuItem { Header = "輸出螢幕", IsEnabled = s.State is AppState.Ready or AppState.Error };
        foreach (var d in s.OutputChoices)
        {
            var item = new MenuItem { Header = d.Label, IsCheckable = true, IsChecked = d.Info.GdiName == s.Output?.Info.GdiName };
            var info = d.Info;
            item.Click += (_, _) => _app.SelectOutput(info);
            outputs.Items.Add(item);
        }
        if (outputs.Items.Count == 0) outputs.IsEnabled = false;
        menu.Items.Add(outputs);

        var flips = new MenuItem { Header = "翻轉模式" };
        foreach (var f in new[] { FlipMode.Horizontal, FlipMode.Vertical, FlipMode.Both })
        {
            var item = new MenuItem { Header = FlipModeText.Long(f) + (f == FlipMode.Horizontal ? "（預設）" : ""), IsCheckable = true, IsChecked = _app.Settings.Flip == f };
            var mode = f;
            item.Click += (_, _) => _app.SetFlip(mode);
            flips.Items.Add(item);
        }
        menu.Items.Add(flips);
        menu.Items.Add(new Separator());

        var open = new MenuItem { Header = "開啟主視窗" };
        open.Click += (_, _) => _app.ShowMainWindow();
        menu.Items.Add(open);
        var settings = new MenuItem { Header = "設定…" };
        settings.Click += (_, _) => _app.OpenSettings(focusHotkey: false);
        menu.Items.Add(settings);
        menu.Items.Add(new Separator());

        var exit = new MenuItem { Header = "結束" };
        exit.Click += (_, _) => _app.Exit();
        menu.Items.Add(exit);
        return menu;
    }

    public void Dispose()
    {
        _icon.Visible = false;
        _icon.Dispose();
        _current?.Dispose();
    }
}
