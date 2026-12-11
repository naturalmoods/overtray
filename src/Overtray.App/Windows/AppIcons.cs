using System.Collections.Concurrent;
using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;

namespace Overtray.App.Windows;

// App icons for the phone page as PNG, read once per app name and kept in memory.
internal sealed class AppIcons
{
    private const int IconSize = 64;
    private const int IconOnly = 0x4; // SIIGBF_ICONONLY

    private readonly ConcurrentDictionary<string, byte[]?> _icons = new(StringComparer.Ordinal);

    // Derived from the app name, so an update or a burst summary of the same app finds the icon too.
    public static string KeyFor(string app) =>
        Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(app)))[..16];

    public byte[]? Get(string id) => _icons.TryGetValue(id, out var png) ? png : null;

    // The icon id when the app's icon is known, otherwise null.
    public string? IdFor(string app)
    {
        var id = KeyFor(app);
        return Get(id) is null ? null : id;
    }

    // Reads the icon the first time an app is seen. A failure is not retried, so an app without an
    // icon is not asked again on every poll.
    public async Task<string?> LoadAsync(string app, string? appUserModelId)
    {
        var id = KeyFor(app);
        if (!_icons.ContainsKey(id))
            _icons[id] = await ReadOnStaThreadAsync(app, appUserModelId).ConfigureAwait(false);

        return IdFor(app);
    }

    // The Start menu entry of the app's AppUserModelId carries its icon, for Store and classic
    // (Win32) apps alike. AppDisplayInfo.GetLogo has none for classic apps such as Thunderbird.
    private static Task<byte[]?> ReadOnStaThreadAsync(string app, string? appUserModelId)
    {
        var done = new TaskCompletionSource<byte[]?>(TaskCreationOptions.RunContinuationsAsynchronously);

        // Shell items want a single-threaded apartment; the polling loop runs on the thread pool.
        var thread = new Thread(() => done.SetResult(Read(appUserModelId) ?? Read(StartMenuIdByName(app)))) { IsBackground = true };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        return done.Task;
    }

    // Some apps notify under an id of their own that the Start menu does not list: Thunderbird's
    // toasts come from "ThunderbirdToast-<hash>", its Start menu entry is "<hash>". Then the entry
    // with the app's display name is the one.
    private static string? StartMenuIdByName(string app)
    {
        try
        {
            dynamic shell = Activator.CreateInstance(Type.GetTypeFromProgID("Shell.Application", throwOnError: true)!)!;
            try
            {
                foreach (dynamic item in shell.NameSpace("shell:AppsFolder").Items())
                {
                    if (string.Equals((string)item.Name, app, StringComparison.OrdinalIgnoreCase))
                        return (string)item.Path;
                }

                return null;
            }
            finally
            {
                Marshal.ReleaseComObject(shell);
            }
        }
        catch (Exception)
        {
            return null;
        }
    }

    private static byte[]? Read(string? appUserModelId)
    {
        if (string.IsNullOrEmpty(appUserModelId))
            return null;

        try
        {
            var iid = typeof(IShellItemImageFactory).GUID;
            if (SHCreateItemFromParsingName($@"shell:AppsFolder\{appUserModelId}", IntPtr.Zero, ref iid, out var factory) != 0)
                return null;

            try
            {
                if (factory.GetImage(new NativeSize(IconSize, IconSize), IconOnly, out var bitmap) != 0)
                    return null;

                try
                {
                    return ToPng(bitmap);
                }
                finally
                {
                    DeleteObject(bitmap);
                }
            }
            finally
            {
                Marshal.ReleaseComObject(factory);
            }
        }
        catch (Exception)
        {
            // Not in the Start menu (system toasts, removed apps): the page shows the name only.
            return null;
        }
    }

    private static byte[]? ToPng(IntPtr bitmap)
    {
        if (GetObject(bitmap, Marshal.SizeOf<NativeBitmap>(), out var info) == 0
            || info.BitsPixel != 32
            || info.Bits == IntPtr.Zero)
        {
            return null;
        }

        // A 32-bit DIB section, premultiplied alpha, rows top-down (checked against Thunderbird and
        // Calculator icons).
        using var source = new Bitmap(info.Width, info.Height, info.WidthBytes, PixelFormat.Format32bppPArgb, info.Bits);
        using var png = new Bitmap(info.Width, info.Height, PixelFormat.Format32bppArgb);
        using (var graphics = Graphics.FromImage(png))
            graphics.DrawImage(source, 0, 0, info.Width, info.Height);

        using var stream = new MemoryStream();
        png.Save(stream, ImageFormat.Png);
        return stream.ToArray();
    }

    [ComImport]
    [Guid("bcc18b79-ba16-442f-80c4-8a59c30c463b")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IShellItemImageFactory
    {
        [PreserveSig]
        int GetImage(NativeSize size, int flags, out IntPtr bitmap);
    }

    [StructLayout(LayoutKind.Sequential)]
    private readonly record struct NativeSize(int Width, int Height);

    [StructLayout(LayoutKind.Sequential)]
    private struct NativeBitmap
    {
        public int Type;
        public int Width;
        public int Height;
        public int WidthBytes;
        public ushort Planes;
        public ushort BitsPixel;
        public IntPtr Bits;
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern int SHCreateItemFromParsingName(
        string path,
        IntPtr bindContext,
        ref Guid riid,
        [MarshalAs(UnmanagedType.Interface)] out IShellItemImageFactory item);

    [DllImport("gdi32.dll", EntryPoint = "GetObjectW", ExactSpelling = true)]
    private static extern int GetObject(IntPtr handle, int size, out NativeBitmap bitmap);

    [DllImport("gdi32.dll", ExactSpelling = true)]
    private static extern bool DeleteObject(IntPtr handle);
}
