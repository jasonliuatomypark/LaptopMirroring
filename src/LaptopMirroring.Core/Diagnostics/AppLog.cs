namespace LaptopMirroring.Core.Diagnostics;

/// <summary>簡易檔案日誌：%LOCALAPPDATA%\LaptopMirroring\app.log（保留最近一次執行）。</summary>
public static class AppLog
{
    private static readonly object Gate = new();
    private static StreamWriter? _writer;
    public static string? FilePath { get; private set; }

    public static void Init(string? path = null)
    {
        path ??= Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "LaptopMirroring", "app.log");
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            _writer = new StreamWriter(new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.ReadWrite)) { AutoFlush = true };
            FilePath = path;
        }
        catch (IOException) { _writer = null; }
    }

    public static void Info(string msg)
    {
        string line = $"{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff} [{Environment.CurrentManagedThreadId}] {msg}";
        lock (Gate)
        {
            _writer?.WriteLine(line);
            System.Diagnostics.Debug.WriteLine(line);
        }
    }

    public static void Close() { lock (Gate) { _writer?.Dispose(); _writer = null; } }
}
