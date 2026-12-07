using System.Buffers.Text;
using System.Security.Cryptography;
using System.Text;

namespace Overtray.Core.Pairing;

public sealed class PairingCodes
{
    private static readonly TimeSpan DefaultLifetime = TimeSpan.FromMinutes(2);
    private const int CodeBytes = 6;

    private readonly TimeProvider _time;
    private readonly TimeSpan _lifetime;
    private readonly int _maxFailedAttempts;
    private readonly Lock _lock = new();

    private string? _current;
    private long _expiresAtUtcTicks;
    private int _failedAttempts;

    public PairingCodes(TimeProvider? time = null, TimeSpan? lifetime = null, int maxFailedAttempts = 5)
    {
        _time = time ?? TimeProvider.System;
        _lifetime = lifetime ?? DefaultLifetime;
        _maxFailedAttempts = maxFailedAttempts;
    }

    // Raised (outside the lock, on the caller's thread) after a code was consumed successfully.
    public event Action? Consumed;

    public string Create()
    {
        string code = Base64Url.EncodeToString(RandomNumberGenerator.GetBytes(CodeBytes));
        lock (_lock)
        {
            _current = code;
            _expiresAtUtcTicks = _time.GetUtcNow().Add(_lifetime).UtcTicks;
            _failedAttempts = 0;
        }

        return code;
    }

    public bool TryConsume(string? code)
    {
        if (!TryConsumeLocked(code))
        {
            return false;
        }

        Consumed?.Invoke();
        return true;
    }

    private bool TryConsumeLocked(string? code)
    {
        lock (_lock)
        {
            string? current = _current;
            if (current is null)
            {
                return false;
            }

            if (_time.GetUtcNow().UtcTicks >= _expiresAtUtcTicks)
            {
                Invalidate();
                return false;
            }

            if (!Matches(current, code))
            {
                if (++_failedAttempts >= _maxFailedAttempts)
                {
                    Invalidate();
                }

                return false;
            }

            Invalidate();
            return true;
        }
    }

    private static bool Matches(string current, string? code)
    {
        // Comparing fixed-length hashes keeps the comparison time independent of the input.
        Span<byte> expected = stackalloc byte[32];
        Span<byte> actual = stackalloc byte[32];
        SHA256.HashData(Encoding.UTF8.GetBytes(current), expected);
        SHA256.HashData(Encoding.UTF8.GetBytes(code ?? string.Empty), actual);
        return CryptographicOperations.FixedTimeEquals(expected, actual);
    }

    private void Invalidate()
    {
        _current = null;
        _failedAttempts = 0;
    }
}
