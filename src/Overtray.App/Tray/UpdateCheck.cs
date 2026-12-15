using System.Net.Http.Headers;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using Overtray.Core.Updates;

namespace Overtray.App.Tray;

// Asks GitHub once a day whether a newer release is out. The request carries nothing but the app's
// version in the User-Agent; installing stays with the user.
internal sealed class UpdateCheck : IDisposable
{
    private const string Repository = "naturalmoods/overtray";
    private static readonly TimeSpan FirstCheck = TimeSpan.FromMinutes(1);
    private static readonly TimeSpan Interval = TimeSpan.FromDays(1);

    private readonly Version _current = typeof(UpdateCheck).Assembly.GetName().Version ?? new Version(0, 0, 0);
    private readonly HttpClient _http = new() { Timeout = TimeSpan.FromSeconds(20) };
    private readonly CancellationTokenSource _cts = new();
    private readonly ILogger<UpdateCheck> _log;
    private Version? _announced;

    public UpdateCheck(ILogger<UpdateCheck> log)
    {
        _log = log;
        // GitHub's API refuses requests without a User-Agent.
        _http.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("Overtray", _current.ToString(3)));
        _http.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("application/vnd.github+json"));
    }

    // Raised on a pool thread, once per newer version.
    public event Action<Version>? Found;

    // Built from the checked tag, not taken from the answer, so it can only open this repository.
    public static Uri ReleasePage(Version version) => new($"https://github.com/{Repository}/releases/tag/v{version.ToString(3)}");

    public void Start() => _ = Task.Run(() => RunAsync(_cts.Token));

    public void Dispose()
    {
        _cts.Cancel();
        _cts.Dispose();
        _http.Dispose();
    }

    private async Task RunAsync(CancellationToken ct)
    {
        try
        {
            // Not at sign-in: the network is often not up yet.
            await Task.Delay(FirstCheck, ct).ConfigureAwait(false);
            using var timer = new PeriodicTimer(Interval);
            do
                await CheckAsync(ct).ConfigureAwait(false);
            while (await timer.WaitForNextTickAsync(ct).ConfigureAwait(false));
        }
        catch (OperationCanceledException)
        {
            // Quitting.
        }
    }

    private async Task CheckAsync(CancellationToken ct)
    {
        try
        {
            using var response = await _http.GetAsync($"https://api.github.com/repos/{Repository}/releases/latest", ct).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
            {
                _log.LogInformation("Update check: GitHub answered {Status}", (int)response.StatusCode);
                return;
            }

            await using var body = await response.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
            using var json = await JsonDocument.ParseAsync(body, cancellationToken: ct).ConfigureAwait(false);
            var tag = json.RootElement.TryGetProperty("tag_name", out var name) && name.ValueKind == JsonValueKind.String
                ? name.GetString()
                : null;

            if (!ReleaseTag.IsNewer(tag, _current) || ReleaseTag.Parse(tag) is not { } latest || latest == _announced)
                return;

            _announced = latest;
            _log.LogInformation("Update check: {Version} is available", latest);
            Found?.Invoke(latest);
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
        {
            // Offline or GitHub unreachable: tomorrow's check tries again.
            _log.LogInformation("Update check failed: {Type}", ex.GetType().Name);
        }
    }
}
