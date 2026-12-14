namespace Overtray.Core.Stats;

// The GPU figure Task Manager shows, from the "GPU Engine(*)\Utilization Percentage" counters:
// per GPU and engine type (3D, Copy, VideoDecode…) the engines' shares are summed over every
// process, and the busiest of those sums is the load.
public static class GpuLoad
{
    // Instance names look like "pid_1234_luid_0x00000000_0x0000D1B4_phys_0_eng_0_engtype_3D".
    // Returns 0..1, or null when no instance name could be read.
    public static double? FromEngines(IEnumerable<KeyValuePair<string, double>> engines)
    {
        var sums = new Dictionary<string, double>(StringComparer.Ordinal);
        foreach (var (name, percent) in engines)
        {
            var luid = name.IndexOf("luid_", StringComparison.Ordinal);
            var engine = luid < 0 ? -1 : name.IndexOf("_eng_", luid, StringComparison.Ordinal);
            var type = engine < 0 ? -1 : name.IndexOf("engtype_", engine, StringComparison.Ordinal);
            if (type < 0 || !double.IsFinite(percent))
                continue;

            var key = string.Concat(name.AsSpan(luid, engine - luid), name.AsSpan(type));
            sums[key] = sums.GetValueOrDefault(key) + percent;
        }

        return sums.Count == 0 ? null : Math.Clamp(sums.Values.Max() / 100, 0, 1);
    }
}
