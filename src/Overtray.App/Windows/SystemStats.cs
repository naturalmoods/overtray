using System.Net.NetworkInformation;
using System.Runtime.InteropServices;
using Overtray.Core.Stats;

namespace Overtray.App.Windows;

// Cpu, Memory and Gpu are 0..1 of the whole machine; Gpu is null where the driver has no GPU
// counters. Down and Up are bytes per second over the network adapters.
internal sealed record SystemLoad(double Cpu, double Memory, double? Gpu, double Down, double Up);

// PC load for the phone's top bar. The phone polls it while the page is visible, so nothing runs
// while no one looks.
internal sealed class SystemStats : IDisposable
{
    // Polls closer together than this (two phones, a quick reload) get the last value: the CPU
    // share needs a stretch of time to be meaningful.
    private const long MinSampleMs = 1000;

    private const string GpuCounterPath = @"\GPU Engine(*)\Utilization Percentage";
    private const uint PdhFmtDouble = 0x200;
    private const uint PdhMoreData = 0x800007D2;

    private readonly object _gate = new();
    private readonly IntPtr _gpuQuery;
    private readonly IntPtr _gpuCounter;
    private ulong _idle;
    private ulong _total;
    private long _received;
    private long _sent;
    private long _sampledAt;
    private double _cpu;
    private double? _gpu;
    private double _down;
    private double _up;

    public SystemStats()
    {
        GetSystemTimes(out _idle, out var kernel, out var user);
        _total = kernel + user;
        (_received, _sent) = NetworkBytes();
        _sampledAt = Environment.TickCount64;

        // A rate counter needs two collections; this is the first.
        if (PdhOpenQuery(null, 0, out var query) != 0)
        {
            query = IntPtr.Zero;
        }
        else if (PdhAddEnglishCounter(query, GpuCounterPath, 0, out _gpuCounter) != 0 || PdhCollectQueryData(query) != 0)
        {
            // No GPU counters (an old or a basic display driver): the page leaves GPU out.
            PdhCloseQuery(query);
            query = IntPtr.Zero;
        }

        _gpuQuery = query;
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

                // An adapter that went away makes the totals drop: count that as no traffic.
                var (received, sent) = NetworkBytes();
                var seconds = (now - _sampledAt) / 1000.0;
                _down = Math.Max(0, (received - _received) / seconds);
                _up = Math.Max(0, (sent - _sent) / seconds);

                _gpu = ReadGpu();
                (_idle, _total, _received, _sent, _sampledAt) = (idle, total, received, sent, now);
            }

            var memory = new MemoryStatus { Length = (uint)Marshal.SizeOf<MemoryStatus>() };
            var memoryLoad = GlobalMemoryStatusEx(ref memory) && memory.TotalPhys > 0
                ? 1 - ((double)memory.AvailPhys / memory.TotalPhys)
                : 0;

            return new SystemLoad(
                Math.Round(_cpu, 3),
                Math.Round(memoryLoad, 3),
                _gpu is { } gpu ? Math.Round(gpu, 3) : null,
                Math.Round(_down),
                Math.Round(_up));
        }
    }

    public void Dispose()
    {
        lock (_gate)
        {
            if (_gpuQuery != IntPtr.Zero)
                PdhCloseQuery(_gpuQuery);
        }
    }

    // Adapters with a default gateway only: the Tailscale and Hyper-V adapters carry traffic that
    // also crosses the real adapter, and would count it twice.
    private static (long Received, long Sent) NetworkBytes()
    {
        long received = 0, sent = 0;
        foreach (var adapter in NetworkInterface.GetAllNetworkInterfaces())
        {
            if (adapter.OperationalStatus != OperationalStatus.Up
                || adapter.NetworkInterfaceType is NetworkInterfaceType.Loopback or NetworkInterfaceType.Tunnel
                || adapter.GetIPProperties().GatewayAddresses.Count == 0)
            {
                continue;
            }

            var stats = adapter.GetIPStatistics();
            received += stats.BytesReceived;
            sent += stats.BytesSent;
        }

        return (received, sent);
    }

    // The wildcard is expanded on every collection, so processes that started meanwhile count too.
    private double? ReadGpu()
    {
        if (_gpuQuery == IntPtr.Zero || PdhCollectQueryData(_gpuQuery) != 0)
            return null;

        uint size = 0;
        if (PdhGetFormattedCounterArray(_gpuCounter, PdhFmtDouble, ref size, out _, IntPtr.Zero) != PdhMoreData)
            return null;

        var buffer = Marshal.AllocHGlobal((int)size);
        try
        {
            if (PdhGetFormattedCounterArray(_gpuCounter, PdhFmtDouble, ref size, out var count, buffer) != 0)
                return null;

            var engines = new List<KeyValuePair<string, double>>((int)count);
            var itemSize = Marshal.SizeOf<CounterItem>();
            for (var i = 0; i < count; i++)
            {
                var item = Marshal.PtrToStructure<CounterItem>(buffer + (i * itemSize));
                // 0 valid, 1 new data; anything else is an error for that instance.
                if (item.Status <= 1 && Marshal.PtrToStringUni(item.Name) is { } name)
                    engines.Add(new(name, item.Value));
            }

            return GpuLoad.FromEngines(engines);
        }
        finally
        {
            Marshal.FreeHGlobal(buffer);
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

    // PDH_FMT_COUNTERVALUE_ITEM_W with a double value: name, status, then the 8-byte aligned union.
    [StructLayout(LayoutKind.Sequential)]
    private struct CounterItem
    {
        public IntPtr Name;
        public uint Status;
        public double Value;
    }

    // FILETIME values read as 100 ns counts.
    [DllImport("kernel32.dll", ExactSpelling = true, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetSystemTimes(out ulong idle, out ulong kernel, out ulong user);

    [DllImport("kernel32.dll", ExactSpelling = true, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GlobalMemoryStatusEx(ref MemoryStatus status);

    [DllImport("pdh.dll", CharSet = CharSet.Unicode, EntryPoint = "PdhOpenQueryW", ExactSpelling = true)]
    private static extern uint PdhOpenQuery(string? dataSource, nint userData, out IntPtr query);

    [DllImport("pdh.dll", CharSet = CharSet.Unicode, EntryPoint = "PdhAddEnglishCounterW", ExactSpelling = true)]
    private static extern uint PdhAddEnglishCounter(IntPtr query, string path, nint userData, out IntPtr counter);

    [DllImport("pdh.dll", ExactSpelling = true)]
    private static extern uint PdhCollectQueryData(IntPtr query);

    [DllImport("pdh.dll", CharSet = CharSet.Unicode, EntryPoint = "PdhGetFormattedCounterArrayW", ExactSpelling = true)]
    private static extern uint PdhGetFormattedCounterArray(IntPtr counter, uint format, ref uint bufferSize, out uint itemCount, IntPtr buffer);

    [DllImport("pdh.dll", ExactSpelling = true)]
    private static extern uint PdhCloseQuery(IntPtr query);
}
