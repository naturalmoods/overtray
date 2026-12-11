using System.Runtime.InteropServices;

namespace Overtray.App.Windows;

// Cpu and Memory are 0..1 of the whole machine.
internal sealed record SystemLoad(double Cpu, double Memory);

// Processor and memory load for the phone's top bar. The phone polls it while the page is visible,
// so nothing runs while no one looks.
internal sealed class SystemStats
{
    // Polls closer together than this (two phones, a quick reload) get the last value: the CPU
    // share needs a stretch of time to be meaningful.
    private const long MinSampleMs = 1000;

    private readonly object _gate = new();
    private ulong _idle;
    private ulong _total;
    private long _sampledAt;
    private double _cpu;

    public SystemStats()
    {
        GetSystemTimes(out _idle, out var kernel, out var user);
        _total = kernel + user;
        _sampledAt = Environment.TickCount64;
    }

    public SystemLoad Read()
    {
        lock (_gate)
        {
            var now = Environment.TickCount64;
            if (now - _sampledAt >= MinSampleMs && GetSystemTimes(out var idle, out var kernel, out var user))
            {
                // Kernel time includes the idle time, so busy = total - idle.
                var total = kernel + user;
                var totalDelta = total - _total;
                if (totalDelta > 0)
                    _cpu = Math.Clamp(1 - ((double)(idle - _idle) / totalDelta), 0, 1);

                (_idle, _total, _sampledAt) = (idle, total, now);
            }

            var memory = new MemoryStatus { Length = (uint)Marshal.SizeOf<MemoryStatus>() };
            var memoryLoad = GlobalMemoryStatusEx(ref memory) && memory.TotalPhys > 0
                ? 1 - ((double)memory.AvailPhys / memory.TotalPhys)
                : 0;

            return new SystemLoad(Math.Round(_cpu, 3), Math.Round(memoryLoad, 3));
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MemoryStatus
    {
        public uint Length;
        public uint MemoryLoad;
        public ulong TotalPhys;
        public ulong AvailPhys;
        public ulong TotalPageFile;
        public ulong AvailPageFile;
        public ulong TotalVirtual;
        public ulong AvailVirtual;
        public ulong AvailExtendedVirtual;
    }

    // FILETIME values read as 100 ns counts.
    [DllImport("kernel32.dll", ExactSpelling = true, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetSystemTimes(out ulong idle, out ulong kernel, out ulong user);

    [DllImport("kernel32.dll", ExactSpelling = true, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GlobalMemoryStatusEx(ref MemoryStatus status);
}
