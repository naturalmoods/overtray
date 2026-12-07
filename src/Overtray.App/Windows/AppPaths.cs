using Windows.ApplicationModel;
using Windows.Storage;

namespace Overtray.App.Windows;

internal static class AppPaths
{
    private const string FolderName = "Overtray";

    private static readonly Lazy<bool> PackageIdentity = new(HasIdentity);
    private static readonly Lazy<string> LocalStatePath = new(CreateLocalState);
    private static readonly Lazy<string> LogsPath = new(() => CreateDirectory(LocalState, "logs"));

    // Package LocalState folder (ApplicationData.Current.LocalFolder.Path); without package identity
    // falls back to %LOCALAPPDATA%\Overtray. Created on first access.
    public static string LocalState => LocalStatePath.Value;

    // LocalState\logs, created on first access.
    public static string Logs => LogsPath.Value;

    // true when the process runs with MSIX package identity.
    public static bool HasPackageIdentity => PackageIdentity.Value;

    private static bool HasIdentity()
    {
        try
        {
            _ = Package.Current;
            return true;
        }
        catch (Exception)
        {
            // Unpackaged processes get InvalidOperationException (or a COMException from the model).
            return false;
        }
    }

    private static string CreateLocalState()
    {
        if (HasPackageIdentity)
        {
            try
            {
                return Directory.CreateDirectory(ApplicationData.Current.LocalFolder.Path).FullName;
            }
            catch (Exception)
            {
                // Broken package registration: a writable plain folder is better than a crash.
            }
        }

        return CreateDirectory(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), FolderName);
    }

    private static string CreateDirectory(string parent, string name) =>
        Directory.CreateDirectory(Path.Combine(parent, name)).FullName;
}
