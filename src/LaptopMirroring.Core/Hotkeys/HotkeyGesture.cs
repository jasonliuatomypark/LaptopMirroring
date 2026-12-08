using System.Text.Json.Serialization;

namespace LaptopMirroring.Core.Hotkeys;

[Flags]
public enum HotkeyModifiers : uint
{
    None = 0,
    Alt = 0x1,
    Control = 0x2,
    Shift = 0x4,
    Win = 0x8,
}

/// <summary>全域快捷鍵組合（RegisterHotKey 的修飾鍵 + 虛擬鍵碼）。</summary>
public sealed record HotkeyGesture(HotkeyModifiers Modifiers, uint VirtualKey)
{
    /// <summary>預設：Ctrl + Alt + Shift + M（PM 2026-12-08 決定，避開 Word/PPT 的 Ctrl+Alt+M 插入註解）。</summary>
    public static HotkeyGesture Default { get; } = new(HotkeyModifiers.Control | HotkeyModifiers.Alt | HotkeyModifiers.Shift, 0x4D);

    /// <summary>規則：至少含 Ctrl / Alt / Win 之一，且主鍵不是修飾鍵本身。</summary>
    [JsonIgnore]
    public bool IsValid =>
        (Modifiers & (HotkeyModifiers.Control | HotkeyModifiers.Alt | HotkeyModifiers.Win)) != 0
        && VirtualKey != 0 && !IsModifierKey(VirtualKey);

    /// <summary>依序列出按鍵名稱，給 Keycap 顯示用。</summary>
    [JsonIgnore]
    public IReadOnlyList<string> Keys
    {
        get
        {
            var keys = new List<string>();
            if (Modifiers.HasFlag(HotkeyModifiers.Control)) keys.Add("Ctrl");
            if (Modifiers.HasFlag(HotkeyModifiers.Alt)) keys.Add("Alt");
            if (Modifiers.HasFlag(HotkeyModifiers.Shift)) keys.Add("Shift");
            if (Modifiers.HasFlag(HotkeyModifiers.Win)) keys.Add("Win");
            keys.Add(KeyName(VirtualKey));
            return keys;
        }
    }

    public override string ToString() => string.Join(" + ", Keys);

    /// <summary>精簡寫法（系統匣選單右側）：Ctrl+Alt+Shift+M。</summary>
    public string ToCompactString() => string.Join("+", Keys);

    public static bool IsModifierKey(uint vk) => vk is
        0x10 or 0x11 or 0x12 // Shift Ctrl Alt
        or 0xA0 or 0xA1 or 0xA2 or 0xA3 or 0xA4 or 0xA5 // L/R Shift Ctrl Alt
        or 0x5B or 0x5C; // L/R Win

    public static string KeyName(uint vk) => vk switch
    {
        >= 0x30 and <= 0x39 => ((char)vk).ToString(),               // 0-9
        >= 0x41 and <= 0x5A => ((char)vk).ToString(),               // A-Z
        >= 0x70 and <= 0x87 => $"F{vk - 0x6F}",                     // F1-F24
        >= 0x60 and <= 0x69 => $"Num {vk - 0x60}",
        0x20 => "Space", 0x0D => "Enter", 0x1B => "Esc", 0x09 => "Tab", 0x08 => "Backspace",
        0x2D => "Insert", 0x2E => "Delete", 0x24 => "Home", 0x23 => "End", 0x21 => "PageUp", 0x22 => "PageDown",
        0x25 => "←", 0x26 => "↑", 0x27 => "→", 0x28 => "↓",
        0x13 => "Pause", 0x91 => "ScrollLock", 0x2C => "PrintScreen",
        0xBA => ";", 0xBB => "=", 0xBC => ",", 0xBD => "-", 0xBE => ".", 0xBF => "/", 0xC0 => "`",
        0xDB => "[", 0xDC => "\\", 0xDD => "]", 0xDE => "'",
        _ => $"0x{vk:X2}"
    };
}
