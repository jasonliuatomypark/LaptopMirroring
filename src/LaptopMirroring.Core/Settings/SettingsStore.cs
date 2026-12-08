using System.Text.Json;
using System.Text.Json.Serialization;

namespace LaptopMirroring.Core.Settings;

/// <summary>以 JSON 保存設定，寫入採「暫存檔 → 取代」避免寫到一半斷電造成檔案損毀。</summary>
public sealed class SettingsStore
{
    private static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() },
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    public string FilePath { get; }

    public SettingsStore(string? filePath = null)
    {
        FilePath = filePath ?? Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "LaptopMirroring", "settings.json");
    }

    /// <summary>讀取設定；檔案不存在或損毀時回傳預設值（損毀檔改名為 .bad 保留）。</summary>
    public AppSettings Load()
    {
        try
        {
            if (!File.Exists(FilePath)) return new AppSettings();
            var s = JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(FilePath), Json) ?? new AppSettings();
            if (s.Hotkey == null || !s.Hotkey.IsValid) s.Hotkey = Hotkeys.HotkeyGesture.Default;
            return s;
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException or NotSupportedException)
        {
            try { File.Copy(FilePath, FilePath + ".bad", overwrite: true); } catch { /* 盡力保留 */ }
            return new AppSettings();
        }
    }

    public void Save(AppSettings settings)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
        string tmp = FilePath + ".tmp";
        File.WriteAllText(tmp, JsonSerializer.Serialize(settings, Json));
        File.Move(tmp, FilePath, overwrite: true);
    }
}
