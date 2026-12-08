namespace LaptopMirroring.Core.Displays;

/// <summary>整數像素矩形（實體像素，虛擬桌面座標）。</summary>
public readonly record struct PixelRect(int Left, int Top, int Width, int Height)
{
    public int Right => Left + Width;
    public int Bottom => Top + Height;
    public override string ToString() => $"{Left},{Top} {Width}x{Height}";
}

/// <summary>
/// 一個「桌面上的螢幕」（GDI 來源，例如 \\.\DISPLAY2）以及它對應的實體顯示器 EDID 資訊。
/// 同步顯示（複製）模式下，多台實體螢幕會共用同一個 GDI 來源，只算一個 DisplayInfo。
/// </summary>
public sealed record DisplayInfo
{
    public required string GdiName { get; init; }          // \\.\DISPLAY1
    public required PixelRect Bounds { get; init; }
    public bool IsPrimary { get; init; }
    public string FriendlyName { get; init; } = "";        // EDID 名稱，可能為空
    public string DevicePath { get; init; } = "";          // \\?\DISPLAY#...，同一台螢幕接同一個孔時穩定
    public ushort EdidManufacturerId { get; init; }
    public ushort EdidProductCodeId { get; init; }
    public bool IsInternal { get; init; }                  // 筆電內建面板（eDP / 內部連接）
    public int TargetCount { get; init; } = 1;
    /// <summary>同步顯示時，共用這個畫面的所有實體螢幕名稱（EDID 友善名稱）。</summary>
    public IReadOnlyList<string> TargetNames { get; init; } = [];             // >1 代表同步顯示（複製）模式

    /// <summary>「顯示器 N」的 N，取自 GDI 名稱。</summary>
    public int Number
    {
        get
        {
            var digits = new string(GdiName.Reverse().TakeWhile(char.IsDigit).Reverse().ToArray());
            return int.TryParse(digits, out int n) ? n : 0;
        }
    }

    public DisplayIdentity Identity => new(DevicePath, EdidManufacturerId, EdidProductCodeId, FriendlyName, GdiName);
}

/// <summary>
/// 用來在設定檔中記住「哪一台螢幕」：優先 DevicePath，其次 EDID（製造商 + 產品碼 + 名稱），最後才是 GDI 名稱。
/// </summary>
public sealed record DisplayIdentity(string DevicePath, ushort EdidManufacturerId, ushort EdidProductCodeId, string FriendlyName, string GdiName)
{
    public bool HasEdid => EdidManufacturerId != 0 || EdidProductCodeId != 0;

    /// <summary>在目前的螢幕清單中找出最符合的那一台；找不到回傳 null。</summary>
    public DisplayInfo? FindIn(IReadOnlyList<DisplayInfo> displays)
    {
        if (!string.IsNullOrEmpty(DevicePath))
        {
            var byPath = displays.FirstOrDefault(d => string.Equals(d.DevicePath, DevicePath, StringComparison.OrdinalIgnoreCase));
            if (byPath != null) return byPath;
        }
        if (HasEdid)
        {
            var byEdid = displays.Where(d => d.EdidManufacturerId == EdidManufacturerId && d.EdidProductCodeId == EdidProductCodeId).ToList();
            if (byEdid.Count == 1) return byEdid[0];
            // 同型號多台：再用名稱與 GDI 名稱縮小
            var refined = byEdid.FirstOrDefault(d => d.GdiName == GdiName) ?? byEdid.FirstOrDefault(d => d.FriendlyName == FriendlyName);
            if (refined != null) return refined;
            return null;
        }
        // 沒有 EDID（例如部分虛擬螢幕）才退回 GDI 名稱
        return displays.FirstOrDefault(d => d.GdiName == GdiName && string.IsNullOrEmpty(d.DevicePath));
    }
}
