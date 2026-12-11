using System.Runtime.InteropServices;
using Microsoft.Extensions.Logging;

namespace Overtray.App.Windows;

// Things the phone may ask the PC's desktop to do. A fixed list: the phone never names a program
// or a command.
internal static class DesktopActions
{
    private const uint WmCommand = 0x0111;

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

    [DllImport("user32.dll", CharSet = CharSet.Unicode, EntryPoint = "FindWindowW", ExactSpelling = true)]
    private static extern IntPtr FindWindow(string className, string? windowName);

    [DllImport("user32.dll", EntryPoint = "PostMessageW", ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool PostMessage(IntPtr window, uint message, nint wParam, IntPtr lParam);
}
