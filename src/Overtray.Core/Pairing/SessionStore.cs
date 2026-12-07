using System.Buffers.Text;
using System.Security.Cryptography;
using System.Text;

namespace Overtray.Core.Pairing;

public sealed class SessionStore
{
    private const int TokenBytes = 32;

    private readonly ISessionStorage _storage;
    private readonly Lock _lock = new();
    private readonly List<byte[]> _hashes = [];

    public SessionStore(ISessionStorage storage)
    {
        ArgumentNullException.ThrowIfNull(storage);
        _storage = storage;

        foreach (string hash in storage.Load())
        {
            if (IsSha256Hex(hash))
            {
                _hashes.Add(Convert.FromHexString(hash));
            }
        }
    }

    public event Action? Revoked;

    public bool HasSession
    {
        get
        {
            lock (_lock)
            {
                return _hashes.Count > 0;
            }
        }
    }

    public string CreateSession()
    {
        string token = Base64Url.EncodeToString(RandomNumberGenerator.GetBytes(TokenBytes));
        byte[] hash = SHA256.HashData(Encoding.UTF8.GetBytes(token));

        Action? revoked;
        lock (_lock)
        {
            revoked = _hashes.Count > 0 ? Revoked : null;
            _hashes.Clear();
            _hashes.Add(hash);
            Save();
        }

        revoked?.Invoke();
        return token;
    }

    public bool Validate(string? token)
    {
        if (string.IsNullOrEmpty(token))
        {
            return false;
        }

        byte[] hash = SHA256.HashData(Encoding.UTF8.GetBytes(token));
        lock (_lock)
        {
            bool match = false;
            foreach (byte[] stored in _hashes)
            {
                // No early exit: the time taken does not reveal which entry matched.
                match |= CryptographicOperations.FixedTimeEquals(stored, hash);
            }

            return match;
        }
    }

    public void RevokeAll()
    {
        Action? revoked;
        lock (_lock)
        {
            if (_hashes.Count == 0)
            {
                return;
            }

            _hashes.Clear();
            Save();
            revoked = Revoked;
        }

        revoked?.Invoke();
    }

    private void Save() => _storage.Save([.. _hashes.Select(h => Convert.ToHexStringLower(h))]);

    private static bool IsSha256Hex(string? hex)
    {
        if (hex is not { Length: 64 })
        {
            return false;
        }

        foreach (char c in hex)
        {
            if (!char.IsAsciiHexDigitLower(c))
            {
                return false;
            }
        }

        return true;
    }
}
