using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Extensions.Logging;

namespace Overtray.App.Windows;

// Things the phone may ask the PC's desktop to do. A fixed list: the phone never names a program
// or a command.
internal static class DesktopActions
{
    private const uint WmCommand = 0x0111;
    private const uint WmSysCommand = 0x0112;
    private const int ScMonitorPower = 0xF170;
    private const int MonitorOff = 2;
    private static readonly IntPtr Broadcast = 0xFFFF; // HWND_BROADCAST
    private const byte MediaNext = 0xB0; // VK_MEDIA_NEXT_TRACK
    private const byte MediaPrevious = 0xB1; // VK_MEDIA_PREV_TRACK
    private const byte MediaPlayPause = 0xB3; // VK_MEDIA_PLAY_PAUSE
    private const uint ExtendedKey = 0x1;
    private const uint KeyUp = 0x2;

    // The taskbar's own "Show desktop" command, the one Win+D sends. Not documented, but stable
    // since Windows 7. Shell.Application.ToggleDesktop returned success from this process and did
    // nothing (tested on Windows 11), while the same call from PowerShell worked.
    private const int ToggleDesktopCommand = 407;

    // Shows the desktop, or brings the windows back when it is already shown: the same as Win+D.
    public static bool ToggleDesktop(ILogger log)
    {
        var taskbar = FindWindow("Shell_TrayWnd", null);
        var done = taskbar != IntPtr.Zero && PostMessage(taskbar, WmCommand, ToggleDesktopCommand, IntPtr.Zero);
        if (done)
            log.LogInformation("Show desktop sent to the taskbar");
        else
            log.LogWarning("Show desktop failed: no taskbar window (Explorer not running?)");

        return done;
    }

    // Turns the displays off; the PC keeps running, and a mouse move or a key brings them back.
    // Posted, not sent: a window that does not answer must not hold the request.
    public static bool ScreenOff(ILogger log)
    {
        var done = PostMessage(Broadcast, WmSysCommand, ScMonitorPower, MonitorOff);
        if (done)
            log.LogInformation("Screen off sent");
        else
            log.LogWarning("Screen off failed: {Error}", Marshal.GetLastPInvokeError());

        return done;
    }

    // The keyboard's media keys: whichever player Windows routes media keys to answers them.
    public static bool PlayPause(ILogger log) => MediaKey(MediaPlayPause, "Play/pause", log);

    public static bool NextTrack(ILogger log) => MediaKey(MediaNext, "Next track", log);

    public static bool PreviousTrack(ILogger log) => MediaKey(MediaPrevious, "Previous track", log);

    private static bool MediaKey(byte key, string name, ILogger log)
    {
        keybd_event(key, 0, ExtendedKey, 0);
        keybd_event(key, 0, ExtendedKey | KeyUp, 0);
        log.LogInformation("{Key} key sent", name);
        return true;
    }

    // Whether the desktop itself is in front, as it is right after Win+D: then the next press brings
    // the windows back. A click on the bare desktop looks the same, the one case this reads wrong.
    public static bool IsDesktopShown()
    {
        var name = new StringBuilder(32);
        return GetClassName(GetForegroundWindow(), name, name.Capacity) > 0
            && name.ToString() is "WorkerW" or "Progman";
    }

    [DllImport("user32.dll", ExactSpelling = true)]
    private static extern IntPtr GetForegroundWindow();

    [DllImport("user32.dll", CharSet = CharSet.Unicode, EntryPoint = "GetClassNameW", ExactSpelling = true)]
    private static extern int GetClassName(IntPtr window, StringBuilder name, int capacity);

    [DllImport("user32.dll", ExactSpelling = true)]
    private static extern void keybd_event(byte key, byte scan, uint flags, nuint extraInfo);

    [DllImport("user32.dll", CharSet = CharSet.Unicode, EntryPoint = "FindWindowW", ExactSpelling = true)]
    private static extern IntPtr FindWindow(string className, string? windowName);

    [DllImport("user32.dll", EntryPoint = "PostMessageW", ExactSpelling = true, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool PostMessage(IntPtr window, uint message, nint wParam, IntPtr lParam);
}
