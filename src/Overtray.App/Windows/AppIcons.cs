using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;
using Windows.ApplicationModel;
using LogoSize = Windows.Foundation.Size;

namespace Overtray.App.Windows;

internal sealed record AppIcon(byte[] Bytes, string ContentType);

// App logos for the phone page, read once per app name and kept in memory.
internal sealed class AppIcons
{
    private const int MaxBytes = 256 * 1024;

    private readonly ConcurrentDictionary<string, AppIcon?> _icons = new(StringComparer.Ordinal);

    private static ReadOnlySpan<byte> Png => [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A];

    private static ReadOnlySpan<byte> Jpeg => [0xFF, 0xD8, 0xFF];

    // Derived from the app name, so an update or a burst summary of the same app finds the icon too.
    public static string KeyFor(string app) =>
        Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(app)))[..16];

    public AppIcon? Get(string id) => _icons.TryGetValue(id, out var icon) ? icon : null;

    // The icon id when the app's logo is known, otherwise null.
    public string? IdFor(string app)
    {
        var id = KeyFor(app);
        return Get(id) is null ? null : id;
    }

    // Reads the logo the first time an app is seen. A failure is not retried, so an app without a
    // logo is not asked again on every poll.
    public async Task<string?> LoadAsync(string app, AppInfo? info)
    {
        var id = KeyFor(app);
        if (!_icons.ContainsKey(id))
            _icons[id] = info is null ? null : await ReadAsync(info).ConfigureAwait(false);

        return IdFor(app);
    }

    private static async Task<AppIcon?> ReadAsync(AppInfo info)
    {
        try
        {
            var reference = info.DisplayInfo.GetLogo(new LogoSize(64, 64));
            using var stream = await reference.OpenReadAsync().AsTask().ConfigureAwait(false);
            if (stream.Size is 0 or > MaxBytes)
                return null;

            var bytes = new byte[stream.Size];
            await using var input = stream.AsStreamForRead();
            await input.ReadExactlyAsync(bytes).ConfigureAwait(false);

            // The browser gets only PNG or JPEG, told apart by their signature rather than by what
            // the stream claims.
            if (bytes.AsSpan().StartsWith(Png))
                return new AppIcon(bytes, "image/png");
            if (bytes.AsSpan().StartsWith(Jpeg))
                return new AppIcon(bytes, "image/jpeg");
            return null;
        }
        catch (Exception)
        {
            // Uninstalled app, or an unpackaged one without a logo: the page shows the name only.
            return null;
        }
    }
}
