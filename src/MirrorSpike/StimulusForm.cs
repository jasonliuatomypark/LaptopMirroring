using System.Diagnostics;

namespace MirrorSpike;

/// <summary>量測用：持續重繪的視窗，讓桌面每一個 vsync 都有變化，Desktop Duplication 才會持續送新畫面。</summary>
public sealed class StimulusForm : Form
{
    private readonly System.Windows.Forms.Timer _timer = new() { Interval = 1 };
    private long _frames;
    private readonly Font _font = new("Consolas", 28, FontStyle.Bold);

    public StimulusForm(Rectangle screen)
    {
        Text = "MirrorSpike 量測刺激視窗（LEFT 文字應在輸出端出現在右邊）";
        StartPosition = FormStartPosition.Manual;
        Bounds = new Rectangle(screen.Left + 80, screen.Top + 80, 640, 360);
        DoubleBuffered = true;
        BackColor = Color.White;
        _timer.Tick += (_, _) => Invalidate();
        _timer.Start();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        _frames++;
        var g = e.Graphics;
        int w = ClientSize.Width, h = ClientSize.Height;
        int x = (int)((Stopwatch.GetTimestamp() * 400 / Stopwatch.Frequency) % Math.Max(1, w - 60));
        g.FillRectangle(Brushes.OrangeRed, x, 0, 60, h);
        g.DrawString("LEFT ←", _font, Brushes.Black, 10, 10);
        g.DrawString($"frame {_frames}", _font, Brushes.Navy, 10, h - 60);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) { _timer.Dispose(); _font.Dispose(); }
        base.Dispose(disposing);
    }
}
