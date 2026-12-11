using System.Reflection;

namespace Overtray.App.Windows;

// Things the phone may ask the PC's desktop to do. A fixed list: the phone never names a program
// or a command.
internal static class DesktopActions
{
    // Shows the desktop, or brings the windows back when it is already shown: the same as Win+D.
    public static bool ToggleDesktop()
    {
        var done = false;
        var thread = new Thread(() =>
        {
            object? shell = null;
            try
            {
                // Shell.Application is the documented automation object (IShellDispatch4.ToggleDesktop).
                var type = Type.GetTypeFromProgID("Shell.Application");
                if (type is null)
                    return;

                shell = Activator.CreateInstance(type);
                type.InvokeMember("ToggleDesktop", BindingFlags.InvokeMethod, null, shell, null);
                done = true;
            }
            catch (Exception)
            {
                // No shell (Explorer restarting): the phone shows the failure.
            }
            finally
            {
                if (shell is not null)
                    System.Runtime.InteropServices.Marshal.ReleaseComObject(shell);
            }
        });

        // Shell automation objects live in a single-threaded apartment.
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        return done;
    }
}
