using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Wpf.Ui.Controls;

namespace LaptopMirroring.App.Views;

/// <summary>
/// D3 S4：標題列圖示依 DPI 選最接近的實體像素版本（16/20/24/32），避免 32px 縮小後糊掉。
/// 素材：design/assets/app/AppIcon-{16,20,24,32}.png（Designer 已針對小尺寸重繪）。
/// </summary>
public static class TitleBarIcon
{
    private static readonly int[] Sizes = [16, 20, 24, 32];

    public static void Apply(ImageIcon icon, Visual dpiSource)
    {
        double scale = VisualTreeHelper.GetDpi(dpiSource).DpiScaleX;
        int wanted = (int)Math.Round(16 * scale);
        int px = Sizes.OrderBy(s => Math.Abs(s - wanted)).ThenByDescending(s => s).First();
        icon.Source = new BitmapImage(new Uri($"pack://application:,,,/Assets/AppIcon-{px}.png"));
        RenderOptions.SetBitmapScalingMode(icon, BitmapScalingMode.HighQuality);
    }
}
