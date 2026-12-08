using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using LaptopMirroring.App.ViewModels;
using LaptopMirroring.Core.Rendering;
using Wpf.Ui.Controls;

namespace LaptopMirroring.App.Views;

public partial class MainWindow : FluentWindow
{
    private readonly MainViewModel _vm;

    /// <summary>true = 真的要關閉（結束程式），false = 只縮到系統匣。</summary>
    public bool AllowClose { get; set; }

    /// <summary>使用者按了關閉（縮到系統匣）。</summary>
    public event Action? HiddenToTray;

    public MainWindow(MainViewModel vm)
    {
        InitializeComponent();
        DataContext = _vm = vm;
        TitleBarIcon.Apply(TitleIcon, this);
        Loaded += (_, _) => MainButton.Focus(); // 主按鈕預設焦點、Enter 觸發
        DpiChanged += (_, _) => TitleBarIcon.Apply(TitleIcon, this);
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        if (!AllowClose)
        {
            e.Cancel = true;
            Hide();
            HiddenToTray?.Invoke();
            return;
        }
        base.OnClosing(e);
    }

    public void FocusMainButton()
    {
        if (IsVisible) MainButton.Focus();
    }

    private void FlipButton_Click(object sender, RoutedEventArgs e)
    {
        FlipMenu.Items.Clear();
        foreach (var f in _vm.FlipModes)
        {
            var item = new System.Windows.Controls.MenuItem
            {
                Header = FlipModeText.Long(f),
                IsCheckable = true,
                IsChecked = f == _vm.Flip,
                Command = _vm.SetFlipCommand,
                CommandParameter = f,
            };
            FlipMenu.Items.Add(item);
        }
        FlipMenu.PlacementTarget = FlipButton;
        FlipMenu.Placement = PlacementMode.Top;
        FlipMenu.IsOpen = true;
    }
}
