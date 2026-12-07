namespace Overtray.Core.Pairing;

public sealed class InMemorySessionStorage : ISessionStorage
{
    private readonly Lock _lock = new();
    private IReadOnlyList<string> _hashes = [];

    public IReadOnlyList<string> Load()
    {
        lock (_lock)
        {
            return [.. _hashes];
        }
    }

    public void Save(IReadOnlyList<string> hashes)
    {
        ArgumentNullException.ThrowIfNull(hashes);
        lock (_lock)
        {
            _hashes = [.. hashes];
        }
    }
}
