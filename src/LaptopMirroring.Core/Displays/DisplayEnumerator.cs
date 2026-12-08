using System.Runtime.InteropServices;
using LaptopMirroring.Core.Native;
using static LaptopMirroring.Core.Native.Win32;

namespace LaptopMirroring.Core.Displays;

/// <summary>列舉目前桌面上的螢幕（需在 PerMonitorV2 DPI 感知的行程中呼叫，座標才是實體像素）。</summary>
public static class DisplayEnumerator
{
    // DISPLAYCONFIG_OUTPUT_TECHNOLOGY
    private const uint TechInternal = 0x80000000;
    private const uint TechDisplayPortEmbedded = 11;
    private const uint TechUdiEmbedded = 13;

    /// <summary>以 GDI 名稱（\\.\DISPLAY1）取得 HMONITOR；找不到回傳 IntPtr.Zero。</summary>
    public static IntPtr GetMonitorHandle(string gdiName)
    {
        IntPtr found = IntPtr.Zero;
        EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero, (IntPtr h, IntPtr _, ref RECT _, IntPtr _) =>
        {
            var mi = new MONITORINFOEX { cbSize = (uint)Marshal.SizeOf<MONITORINFOEX>() };
            if (GetMonitorInfo(h, ref mi) && string.Equals(mi.szDevice, gdiName, StringComparison.OrdinalIgnoreCase))
            {
                found = h;
                return false;
            }
            return true;
        }, IntPtr.Zero);
        return found;
    }

    /// <summary>目前更新率（Hz）；取不到回傳 0。</summary>
    public static int GetRefreshRate(string gdiName)
    {
        var dm = new DEVMODE { dmSize = (ushort)Marshal.SizeOf<DEVMODE>() };
        if (!EnumDisplaySettings(gdiName, ENUM_CURRENT_SETTINGS, ref dm)) return 0;
        return dm.dmDisplayFrequency is > 1 and < 1000 ? (int)dm.dmDisplayFrequency : 0;
    }

    public static IReadOnlyList<DisplayInfo> GetDisplays()
    {
        var monitors = new List<(string device, PixelRect bounds, bool primary)>();
        EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero, (IntPtr h, IntPtr _, ref RECT _, IntPtr _) =>
        {
            var mi = new MONITORINFOEX { cbSize = (uint)Marshal.SizeOf<MONITORINFOEX>() };
            if (GetMonitorInfo(h, ref mi))
            {
                var r = mi.rcMonitor;
                monitors.Add((mi.szDevice, new PixelRect(r.Left, r.Top, r.Right - r.Left, r.Bottom - r.Top), (mi.dwFlags & MONITORINFOF_PRIMARY) != 0));
            }
            return true;
        }, IntPtr.Zero);

        var targets = QueryTargets();
        var result = new List<DisplayInfo>();
        foreach (var (device, bounds, primary) in monitors)
        {
            var t = targets.Where(x => string.Equals(x.gdi, device, StringComparison.OrdinalIgnoreCase)).ToList();
            var first = t.FirstOrDefault();
            result.Add(new DisplayInfo
            {
                GdiName = device,
                Bounds = bounds,
                IsPrimary = primary,
                FriendlyName = first.name ?? "",
                DevicePath = first.path ?? "",
                EdidManufacturerId = first.mfg,
                EdidProductCodeId = first.product,
                IsInternal = first.tech is TechInternal or TechDisplayPortEmbedded or TechUdiEmbedded,
                TargetCount = Math.Max(1, t.Count),
                TargetNames = t.Select(x => string.IsNullOrEmpty(x.name) ? (x.tech is TechInternal or TechDisplayPortEmbedded or TechUdiEmbedded ? "內建螢幕" : "外接顯示器") : x.name).ToList(),
            });
        }
        return result.OrderBy(d => d.Number).ToList();
    }

    private static List<(string gdi, string name, string path, ushort mfg, ushort product, uint tech)> QueryTargets()
    {
        var list = new List<(string, string, string, ushort, ushort, uint)>();
        try
        {
            DISPLAYCONFIG_PATH_INFO[] paths;
            DISPLAYCONFIG_MODE_INFO[] modes;
            int err;
            uint np, nm;
            do
            {
                if (GetDisplayConfigBufferSizes(QDC_ONLY_ACTIVE_PATHS, out np, out nm) != 0) return list;
                paths = new DISPLAYCONFIG_PATH_INFO[np];
                modes = new DISPLAYCONFIG_MODE_INFO[nm];
                err = QueryDisplayConfig(QDC_ONLY_ACTIVE_PATHS, ref np, paths, ref nm, modes, IntPtr.Zero);
            } while (err == ERROR_INSUFFICIENT_BUFFER);
            if (err != 0) return list;

            for (int i = 0; i < np; i++)
            {
                var p = paths[i];
                var src = new DISPLAYCONFIG_SOURCE_DEVICE_NAME
                {
                    header = new DISPLAYCONFIG_DEVICE_INFO_HEADER
                    {
                        type = DISPLAYCONFIG_DEVICE_INFO_GET_SOURCE_NAME,
                        size = (uint)Marshal.SizeOf<DISPLAYCONFIG_SOURCE_DEVICE_NAME>(),
                        adapterId = p.sourceInfo.adapterId,
                        id = p.sourceInfo.id,
                    }
                };
                if (DisplayConfigGetDeviceInfo(ref src) != 0) continue;

                var tgt = new DISPLAYCONFIG_TARGET_DEVICE_NAME
                {
                    header = new DISPLAYCONFIG_DEVICE_INFO_HEADER
                    {
                        type = DISPLAYCONFIG_DEVICE_INFO_GET_TARGET_NAME,
                        size = (uint)Marshal.SizeOf<DISPLAYCONFIG_TARGET_DEVICE_NAME>(),
                        adapterId = p.targetInfo.adapterId,
                        id = p.targetInfo.id,
                    }
                };
                if (DisplayConfigGetDeviceInfo(ref tgt) != 0) continue;
                list.Add((src.viewGdiDeviceName, tgt.monitorFriendlyDeviceName ?? "", tgt.monitorDevicePath ?? "",
                    tgt.edidManufactureId, tgt.edidProductCodeId, p.targetInfo.outputTechnology));
            }
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException)
        {
            // 不支援 DisplayConfig 時只用 GDI 資訊
        }
        return list;
    }
}
