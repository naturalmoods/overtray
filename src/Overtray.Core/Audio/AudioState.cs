namespace Overtray.Core.Audio;

public sealed record AudioDevice(string Id, string Name);

// Volume (0..1) and Muted belong to the default device; 0 and false when there is none.
public sealed record AudioState(bool Available, string? DefaultId, IReadOnlyList<AudioDevice> Devices, float Volume = 0, bool Muted = false)
{
    public static AudioState Unavailable { get; } = new(false, null, []);
}
