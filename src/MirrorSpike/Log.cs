namespace MirrorSpike;

internal static class Log
{
    private static readonly object Gate = new();
    private static StreamWriter? _writer;

    public static void Init(string? path)
    {
        path ??= Path.Combine(AppContext.BaseDirectory, "mirrorspike.log");
        _writer = new StreamWriter(path, append: false) { AutoFlush = true };
        Info($"log -> {path}");
    }

    public static void Info(string msg)
    {
        string line = $"{DateTime.Now:HH:mm:ss.fff} {msg}";
        lock (Gate)
        {
            _writer?.WriteLine(line);
            System.Diagnostics.Debug.WriteLine(line);
        }
    }

    public static void Close() { lock (Gate) { _writer?.Dispose(); _writer = null; } }
}
