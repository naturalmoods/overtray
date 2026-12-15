using Overtray.Core.Stats;

namespace Overtray.Core.Tests;

public sealed class GpuLoadTests
{
    private static KeyValuePair<string, double> Engine(int pid, string luid, int engine, string type, double percent) =>
        new($"pid_{pid}_luid_0x00000000_{luid}_phys_0_eng_{engine}_engtype_{type}", percent);

    [Fact]
    public void Sums_processes_per_engine_type_and_takes_the_busiest()
    {
        var load = GpuLoad.FromEngines(
        [
            Engine(10, "0x0000D1B4", 0, "3D", 30),
            Engine(20, "0x0000D1B4", 0, "3D", 25),
            Engine(10, "0x0000D1B4", 4, "VideoDecode", 40),
            Engine(30, "0x0000D1B4", 1, "Copy", 5),
        ]);

        Assert.Equal(0.55, load!.Value, 3);
    }

    [Fact]
    public void Keeps_gpus_apart_and_caps_at_one()
    {
        Assert.Equal(0.6, GpuLoad.FromEngines([Engine(1, "0x0000AAAA", 0, "3D", 60), Engine(1, "0x0000BBBB", 0, "3D", 50)])!.Value, 3);
        Assert.Equal(1, GpuLoad.FromEngines([Engine(1, "0x0000AAAA", 0, "3D", 80), Engine(2, "0x0000AAAA", 0, "3D", 70)]));
    }

    [Fact]
    public void Null_without_readable_instances()
    {
        Assert.Null(GpuLoad.FromEngines([]));
        Assert.Null(GpuLoad.FromEngines([new("_Total", 12)]));
    }
}
