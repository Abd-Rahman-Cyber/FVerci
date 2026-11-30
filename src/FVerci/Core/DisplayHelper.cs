using System.Runtime.InteropServices;

namespace Verci.Core;

public sealed record DisplayInfo(
    string DeviceName,
    string FriendlyName,
    int Left,
    int Top,
    int Width,
    int Height,
    bool IsPrimary);

/// <summary>
/// Enumerates physical monitors for multi-display overlay management.
/// </summary>
public static partial class DisplayHelper
{
    private delegate bool MonitorEnumProc(IntPtr hMonitor, IntPtr hdcMonitor, ref Rect lprcMonitor, IntPtr dwData);

    [DllImport("user32.dll")]
    private static extern bool EnumDisplayMonitors(IntPtr hdc, IntPtr lprcClip, MonitorEnumProc lpfnEnum, IntPtr dwData);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern bool GetMonitorInfoW(IntPtr hMonitor, ref MonitorInfoEx lpmi);

    [StructLayout(LayoutKind.Sequential)]
    private struct Rect
    {
        public int Left, Top, Right, Bottom;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct MonitorInfoEx
    {
        public int cbSize;
        public Rect rcMonitor;
        public Rect rcWork;
        public uint dwFlags;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)]
        public string szDevice;
    }

    public static List<DisplayInfo> GetDisplays()
    {
        var result = new List<DisplayInfo>();
        int index = 1;

        EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero, (IntPtr hMon, IntPtr hdc, ref Rect rect, IntPtr data) =>
        {
            var mi = new MonitorInfoEx { cbSize = Marshal.SizeOf<MonitorInfoEx>() };
            if (GetMonitorInfoW(hMon, ref mi))
            {
                bool isPrimary = (mi.dwFlags & 1) != 0;
                int w = mi.rcMonitor.Right - mi.rcMonitor.Left;
                int h = mi.rcMonitor.Bottom - mi.rcMonitor.Top;
                string label = isPrimary
                    ? $"Display {index} (Primary · {w}×{h})"
                    : $"Display {index} ({w}×{h})";
                result.Add(new DisplayInfo(
                    mi.szDevice,
                    label,
                    mi.rcMonitor.Left,
                    mi.rcMonitor.Top,
                    w,
                    h,
                    isPrimary));
                index++;
            }
            return true;
        }, IntPtr.Zero);

        return result;
    }
}
