using Microsoft.Win32;

namespace LaptopMirroring.Core.Startup;

/// <summary>
/// R8：開機自動啟動（HKCU\...\Run，不需要系統管理員權限）。
/// <para>
/// 狀態以登錄檔為準：使用者也可能在「工作管理員 → 開機」或「設定 → 應用程式 → 啟動」停用，
/// 那會寫入 Explorer\StartupApproved\Run（第一個位元組是奇數 = 已停用），所以兩邊都要看。
/// </para>
/// </summary>
public sealed class AutoStartManager
{
    public const string DefaultRunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    public const string DefaultApprovedKey = @"Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\Run";
    public const string ValueName = "LaptopMirroring";
    public const string TrayArg = "--tray";

    private readonly string _runKey, _approvedKey;

    /// <param name="runKey">測試時可指定別的 HKCU 子機碼。</param>
    public AutoStartManager(string runKey = DefaultRunKey, string approvedKey = DefaultApprovedKey)
    {
        _runKey = runKey;
        _approvedKey = approvedKey;
    }

    /// <summary>登錄檔要寫入的指令：完整路徑加引號，縮到系統匣時加 --tray。</summary>
    public static string BuildCommand(string exePath, bool startMinimized) =>
        $"\"{exePath}\"" + (startMinimized ? " " + TrayArg : "");

    public string? ReadCommand()
    {
        using var k = Registry.CurrentUser.OpenSubKey(_runKey);
        return k?.GetValue(ValueName) as string;
    }

    /// <summary>Run 有值，而且沒有被工作管理員停用。</summary>
    public bool IsEnabled()
    {
        if (string.IsNullOrWhiteSpace(ReadCommand())) return false;
        using var a = Registry.CurrentUser.OpenSubKey(_approvedKey);
        return !(a?.GetValue(ValueName) is byte[] b && b.Length > 0 && (b[0] & 1) == 1);
    }

    public void Enable(string exePath, bool startMinimized)
    {
        using (var k = Registry.CurrentUser.CreateSubKey(_runKey))
            k.SetValue(ValueName, BuildCommand(exePath, startMinimized), RegistryValueKind.String);
        // 刪掉「已停用」標記（沒有標記 = 啟用），讓使用者在我們的設定頁重新開啟時真的生效
        using var a = Registry.CurrentUser.OpenSubKey(_approvedKey, writable: true);
        a?.DeleteValue(ValueName, throwOnMissingValue: false);
    }

    public void Disable()
    {
        using (var k = Registry.CurrentUser.OpenSubKey(_runKey, writable: true))
            k?.DeleteValue(ValueName, throwOnMissingValue: false);
        using var a = Registry.CurrentUser.OpenSubKey(_approvedKey, writable: true);
        a?.DeleteValue(ValueName, throwOnMissingValue: false);
    }

    /// <summary>
    /// 啟動時呼叫：已啟用但路徑或 --tray 不一致（例如使用者把 exe 搬到別的資料夾、改了設定）就改寫。
    /// 回傳 true 代表有修正。
    /// </summary>
    public bool Repair(string exePath, bool startMinimized)
    {
        if (!IsEnabled()) return false;
        string want = BuildCommand(exePath, startMinimized);
        if (string.Equals(ReadCommand(), want, StringComparison.OrdinalIgnoreCase)) return false;
        Enable(exePath, startMinimized);
        return true;
    }
}
