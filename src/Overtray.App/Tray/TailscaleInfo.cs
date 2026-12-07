using System.ComponentModel;
using System.Diagnostics;
using System.Text.Json;

namespace Overtray.App.Tray;

internal static class TailscaleInfo
{
    private const int TimeoutMs = 5000;

    private static readonly string FallbackPath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
        "Tailscale",
        "tailscale.exe");

    private const string SetupHint =
        "Install Tailscale on the PC and sign in, enable MagicDNS and HTTPS certificates in the "
        + "admin console, then run:\n\n    tailscale serve --bg http://127.0.0.1:47800\n\n"
        + "See docs/SETUP.md for details.";

    // Returns the PC's tailnet DNS name without the trailing dot, or null with a message for the user.
    public static string? GetDnsName(out string problem)
    {
        string? json = Run(out problem);
        return json is null ? null : Parse(json, out problem);
    }

    private static string? Run(out string problem)
    {
        problem = string.Empty;
        try
        {
            using Process? process = Start();

            if (process is null)
            {
                problem = "Tailscale was not found.\n\n" + SetupHint;
                return null;
            }

            Task<string> output = process.StandardOutput.ReadToEndAsync();
            if (!process.WaitForExit(TimeoutMs))
            {
                process.Kill();
                problem = "Tailscale did not answer.\n\n" + SetupHint;
                return null;
            }

            if (process.ExitCode != 0)
            {
                problem = "Tailscale is not running or not signed in.\n\n" + SetupHint;
                return null;
            }

            if (!output.Wait(TimeoutMs))
            {
                problem = "Tailscale did not answer.\n\n" + SetupHint;
                return null;
            }

            return output.Result;
        }
        catch (Exception)
        {
            problem = "Tailscale is not installed or not running.\n\n" + SetupHint;
            return null;
        }
    }

    private static Process? Start()
    {
        try
        {
            return Process.Start(StartInfo("tailscale"));
        }
        catch (Win32Exception)
        {
            // A packaged app can inherit a PATH without Tailscale; its installer folder is not on it.
            return File.Exists(FallbackPath) ? Process.Start(StartInfo(FallbackPath)) : null;
        }
    }

    private static ProcessStartInfo StartInfo(string fileName) => new(fileName, "status --json")
    {
        CreateNoWindow = true,
        RedirectStandardOutput = true,
        UseShellExecute = false,
    };

    private static string? Parse(string json, out string problem)
    {
        try
        {
            using JsonDocument document = JsonDocument.Parse(json);
            if (document.RootElement.TryGetProperty("Self", out JsonElement self)
                && self.TryGetProperty("DNSName", out JsonElement dns)
                && dns.GetString() is { Length: > 1 } name)
            {
                problem = string.Empty;
                return name.TrimEnd('.');
            }
        }
        catch (JsonException)
        {
        }

        problem = "Tailscale has no DNS name (MagicDNS or HTTPS certificates are off).\n\n" + SetupHint;
        return null;
    }
}
