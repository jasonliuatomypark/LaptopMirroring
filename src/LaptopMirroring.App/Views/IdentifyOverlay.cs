using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using LaptopMirroring.Core.Displays;

namespace LaptopMirroring.App.Views;

/// <summary>W5：在每個螢幕中央顯示大號碼與角色 2 秒後淡出。</summary>
public sealed class IdentifyOverlay : Window
{
    [DllImport("user32.dll")] private static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int cx, int cy, uint flags);
    [DllImport("user32.dll")] private static extern bool GetWindowRect(IntPtr h, out RECT r);
    [StructLayout(LayoutKind.Sequential)] private struct RECT { public int L, T, R, B; }
    private const uint SWP_NOSIZE = 0x1, SWP_NOZORDER = 0x4, SWP_NOACTIVATE = 0x10;

    private readonly PixelRect _bounds;

    public IdentifyOverlay(DisplayInfo display, string role)
    {
        _bounds = display.Bounds;
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        Topmost = true;
        ShowInTaskbar = false;
        ShowActivated = false;
        ResizeMode = ResizeMode.NoResize;
        Width = 240; Height = 240;
        WindowStartupLocation = WindowStartupLocation.Manual;
        Left = -32000; Top = -32000;

        Content = new Border
        {
            CornerRadius = new CornerRadius(16),
            Background = new SolidColorBrush(Color.FromArgb(0xE0, 0x20, 0x20, 0x20)),
            Child = new StackPanel
            {
                VerticalAlignment = VerticalAlignment.Center,
                Children =
                {
                    new TextBlock { Text = display.Number.ToString(), FontSize = 120, FontWeight = FontWeights.SemiBold, Foreground = Brushes.White, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, -16, 0, 0) },
                    new TextBlock { Text = role, FontSize = 18, Foreground = Brushes.White, HorizontalAlignment = HorizontalAlignment.Center, TextAlignment = TextAlignment.Center, TextWrapping = TextWrapping.Wrap },
                }
            }
        };

        SourceInitialized += (_, _) => Center();
        Loaded += (_, _) => { Center(); StartFade(); };
        DpiChanged += (_, _) => Dispatcher.BeginInvoke(Center, DispatcherPriority.Loaded);
    }

    /// <summary>用實體像素把視窗放到該螢幕正中央（跨不同 DPI 螢幕也正確）。</summary>
    private void Center()
    {
        var hwnd = new WindowInteropHelper(this).Handle;
        if (hwnd == IntPtr.Zero) return;
        GetWindowRect(hwnd, out var r);
        int w = r.R - r.L, h = r.B - r.T;
        SetWindowPos(hwnd, IntPtr.Zero, _bounds.Left + (_bounds.Width - w) / 2, _bounds.Top + (_bounds.Height - h) / 2, 0, 0,
            SWP_NOSIZE | SWP_NOZORDER | SWP_NOACTIVATE);
    }

    private void StartFade()
    {
        var anim = new DoubleAnimation(1, 0, TimeSpan.FromMilliseconds(400)) { BeginTime = TimeSpan.FromSeconds(2) };
        anim.Completed += (_, _) => Close();
        BeginAnimation(OpacityProperty, anim);
    }

    public static void ShowAll(IReadOnlyList<DisplayInfo> displays, DisplayInfo? source, DisplayInfo? output)
    {
        foreach (var d in displays)
        {
            string role = d.GdiName == source?.GdiName ? "來源"
                : d.GdiName == output?.GdiName ? "讀稿機（輸出）"
                : "";
            new IdentifyOverlay(d, role).Show();
        }
    }
}
