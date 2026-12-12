using System.Runtime.InteropServices;
using Microsoft.Extensions.Logging;

namespace Overtray.App.Windows;

// The brightness of the PC's monitors over DDC/CI, one value for all of them. A monitor that does
// not answer (DDC/CI off in its own menu, some docks and adapters) is skipped.
// shortcut: no laptop panel, which needs WMI (WmiMonitorBrightnessMethods); add it if a laptop user asks.
internal static class MonitorBrightness
{
    // DDC/CI is slow (tens of milliseconds a call) and monitors drop overlapping commands.
    private static readonly Lock Gate = new();

    // The average brightness of the monitors that answer, as 0..100; null when none does.
    public static int? Read()
    {
        lock (Gate)
        {
            var levels = new List<double>();
            ForEachMonitor(monitor =>
            {
                if (GetMonitorBrightness(monitor, out uint min, out uint current, out uint max) && max > min)
                    levels.Add((Math.Clamp(current, min, max) - min) * 100.0 / (max - min));
            });
            return levels.Count == 0 ? null : (int)Math.Round(levels.Average());
        }
    }

    // Sets every monitor that answers to the same share (0..100) of its own range.
    public static bool Set(int percent, ILogger log)
    {
        lock (Gate)
        {
            int done = 0, seen = 0;
            ForEachMonitor(monitor =>
            {
                seen++;
                if (GetMonitorBrightness(monitor, out uint min, out _, out uint max) && max > min
                    && SetMonitorBrightness(monitor, (uint)Math.Round(min + (max - min) * percent / 100.0)))
                {
                    done++;
                }
            });
            log.LogInformation("Brightness {Percent}% set on {Done} of {Seen} monitors", percent, done, seen);
            return done > 0;
        }
    }

    private static void ForEachMonitor(Action<IntPtr> use)
    {
        var displays = new List<IntPtr>();
        EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero, (display, _, _, _) => { displays.Add(display); return true; }, IntPtr.Zero);

        foreach (IntPtr display in displays)
        {
            if (!GetNumberOfPhysicalMonitorsFromHMONITOR(display, out uint count) || count == 0)
                continue;

            var physical = new PhysicalMonitor[count];
            if (!GetPhysicalMonitorsFromHMONITOR(display, count, physical))
                continue;

            try
            {
                foreach (PhysicalMonitor monitor in physical)
                    use(monitor.Handle);
            }
            finally
            {
                DestroyPhysicalMonitors(count, physical);
            }
        }
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct PhysicalMonitor
    {
        public IntPtr Handle;

        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)]
        public string Description;
    }

    private delegate bool MonitorEnumProc(IntPtr display, IntPtr hdc, IntPtr rect, IntPtr data);

    [DllImport("user32.dll", ExactSpelling = true)]
    private static extern bool EnumDisplayMonitors(IntPtr hdc, IntPtr clip, MonitorEnumProc callback, IntPtr data);

    [DllImport("dxva2.dll", ExactSpelling = true)]
    private static extern bool GetNumberOfPhysicalMonitorsFromHMONITOR(IntPtr display, out uint count);

    [DllImport("dxva2.dll", ExactSpelling = true)]
    private static extern bool GetPhysicalMonitorsFromHMONITOR(IntPtr display, uint count, [Out] PhysicalMonitor[] monitors);

    [DllImport("dxva2.dll", ExactSpelling = true)]
    private static extern bool DestroyPhysicalMonitors(uint count, PhysicalMonitor[] monitors);

    [DllImport("dxva2.dll", ExactSpelling = true)]
    private static extern bool GetMonitorBrightness(IntPtr monitor, out uint min, out uint current, out uint max);

    [DllImport("dxva2.dll", ExactSpelling = true)]
    private static extern bool SetMonitorBrightness(IntPtr monitor, uint brightness);
}
