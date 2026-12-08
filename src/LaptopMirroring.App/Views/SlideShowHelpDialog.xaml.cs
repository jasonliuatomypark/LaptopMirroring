using System.Windows;
using Wpf.Ui.Controls;

namespace LaptopMirroring.App.Views;

/// <summary>D-PPT 對話框。DialogResult = true 代表使用者選了方法 A。</summary>
public partial class SlideShowHelpDialog : FluentWindow
{
    public SlideShowHelpDialog(bool methodAAvailable)
    {
        InitializeComponent();
        if (!methodAAvailable)
        {
            // spec §5.6「方法 A 不可用時」：外框改次要色、75% 不透明、加 Caution 說明；不顯示 Primary 按鈕
            MethodACard.BorderBrush = (System.Windows.Media.Brush)FindResource("ControlStrokeColorSecondaryBrush");
            MethodACard.Opacity = 0.75;
            RecommendBadge.Visibility = Visibility.Collapsed;
            MethodAUnavailable.Visibility = Visibility.Visible;
            PrimaryButton.Visibility = Visibility.Collapsed;
            PrimaryColumn.Width = new GridLength(0);
            GapColumn.Width = new GridLength(0);
            LaterButton.Content = "知道了";
            LaterButton.IsDefault = true;
        }
        Loaded += (_, _) => (methodAAvailable ? PrimaryButton : LaterButton).Focus();
    }

    private void Primary_Click(object sender, RoutedEventArgs e) => DialogResult = true;
    private void Later_Click(object sender, RoutedEventArgs e) => DialogResult = false;
}
