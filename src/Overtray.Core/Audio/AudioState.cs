namespace Overtray.Core.Audio;

public sealed record AudioDevice(string Id, string Name);

public sealed record AudioState(bool Available, string? DefaultId, IReadOnlyList<AudioDevice> Devices)
{
    public static AudioState Unavailable { get; } = new(false, null, []);
}
