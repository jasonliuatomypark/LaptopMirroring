namespace LaptopMirroring.Core.Capture;

/// <summary>
/// 把 DXGI 三種游標格式轉成 BGRA（非預乘）。XOR 反相像素無法單純用 alpha 混合表現，先近似為黑色不透明。
/// </summary>
public static class CursorShapeConverter
{
    public const int Monochrome = 1, Color = 2, MaskedColor = 4;

    public static CursorShape Convert(int type, int width, int height, int pitch, int hotX, int hotY, byte[] buf)
    {
        int w = width;
        int h = type == Monochrome ? height / 2 : height;
        var outp = new byte[w * h * 4];
        for (int y = 0; y < h; y++)
        for (int x = 0; x < w; x++)
        {
            int o = (y * w + x) * 4;
            byte b, g, r, a;
            if (type == Monochrome)
            {
                int bit = 0x80 >> (x % 8);
                bool and = (buf[y * pitch + x / 8] & bit) != 0;
                bool xor = (buf[(y + h) * pitch + x / 8] & bit) != 0;
                if (and && !xor) { b = g = r = 0; a = 0; }
                else if (!and && !xor) { b = g = r = 0; a = 255; }
                else if (!and && xor) { b = g = r = 255; a = 255; }
                else { b = g = r = 0; a = 255; }
            }
            else
            {
                int i = y * pitch + x * 4;
                b = buf[i]; g = buf[i + 1]; r = buf[i + 2]; a = buf[i + 3];
                if (type == MaskedColor)
                {
                    if (a == 0) a = 255;
                    else { a = (b | g | r) == 0 ? (byte)0 : (byte)255; if (a != 0) { b = g = r = 0; } }
                }
            }
            outp[o] = b; outp[o + 1] = g; outp[o + 2] = r; outp[o + 3] = a;
        }
        return new CursorShape { Width = w, Height = h, HotX = hotX, HotY = hotY, Bgra = outp };
    }
}
