using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using Overtray.Core;
using Overtray.Core.Pairing;

namespace Overtray.App.Windows;

// Session hashes on disk, DPAPI-protected for the current user: a copied file is useless
// on another account. Notification data never reaches this file.
internal sealed class DpapiSessionFile : ISessionStorage
{
    // Domain separation: another application's DPAPI blob cannot be dropped in unnoticed.
    private static readonly byte[] Entropy = "Overtray.SessionStore.v1"u8.ToArray();

    private readonly string _path;
    private readonly ILogger<DpapiSessionFile> _log;

    public DpapiSessionFile(string path, ILogger<DpapiSessionFile> log)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        _path = path;
        _log = log;
    }

    public IReadOnlyList<string> Load()
    {
        try
        {
            if (!File.Exists(_path))
                return [];

            var json = ProtectedData.Unprotect(
                File.ReadAllBytes(_path),
                Entropy,
                DataProtectionScope.CurrentUser);

            var hashes = JsonSerializer.Deserialize<List<string>>(json, OvertrayJson.Options);
            return hashes is null ? [] : [.. hashes.Where(hash => !string.IsNullOrEmpty(hash))];
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or CryptographicException or JsonException or NotSupportedException)
        {
            // Corrupt or foreign blob: re-pairing beats refusing to start.
            _log.LogWarning(
                "Session file is unreadable ({Type} 0x{HResult:X8})",
                ex.GetType().Name,
                ex.HResult);
            return [];
        }
    }

    public void Save(IReadOnlyList<string> hashes)
    {
        try
        {
            var json = JsonSerializer.SerializeToUtf8Bytes(hashes, OvertrayJson.Options);
            var data = ProtectedData.Protect(json, Entropy, DataProtectionScope.CurrentUser);

            var temp = _path + ".tmp";
            File.WriteAllBytes(temp, data);
            File.Move(temp, _path, overwrite: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or CryptographicException or NotSupportedException)
        {
            // The in-memory session keeps working; only restart-proof persistence is lost.
            _log.LogWarning(
                "Session file could not be written ({Type} 0x{HResult:X8})",
                ex.GetType().Name,
                ex.HResult);
        }
    }
}
