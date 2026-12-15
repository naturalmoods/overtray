using System.Globalization;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;
using Overtray.App.Windows;
using Overtray.Core;
using Overtray.Core.Events;
using Overtray.Core.Pairing;

namespace Overtray.App.Web;

internal static class Endpoints
{
    private static readonly TimeSpan KeepAlive = TimeSpan.FromSeconds(20);
    private static readonly TimeSpan MeterInterval = TimeSpan.FromMilliseconds(50);

    public static void Map(WebApplication app)
    {
        string webRoot = app.Environment.WebRootPath ?? Path.Combine(AppContext.BaseDirectory, "wwwroot");

        // The two pages are public; the page itself shows the "not paired" screen after a 401.
        app.MapGet("/", () => Results.File(Path.Combine(webRoot, "index.html"), "text/html; charset=utf-8"));
        app.MapGet("/pair", () => Results.File(Path.Combine(webRoot, "pair.html"), "text/html; charset=utf-8"));

        app.MapPost("/api/pair", PairAsync);
        app.MapGet("/api/state", (EventQueue queue) => Results.Json(queue.GetState(), OvertrayJson.Options));
        app.MapGet("/api/events", StreamAsync);
        app.MapPost("/api/audio/default", SetDefaultAsync);
        app.MapPost("/api/audio/volume", SetVolumeAsync);
        app.MapPost("/api/notifications/{id:long}/clear", ClearNotification);
        app.MapGet("/api/icons/{id}", GetIcon);
        app.MapGet("/api/meter", MeterAsync);
        app.MapPost("/api/pc/brightness", SetBrightnessAsync);
        app.MapPost("/api/pc/{action}", PcAction);
        app.MapGet("/api/pc/state", async (ILogger<WebHost> log) => Results.Json(
            new
            {
                playing = await NowPlaying.IsPlayingAsync(log),
                desktopShown = DesktopActions.IsDesktopShown(),
                screenOn = DisplayPower.IsOn,
                brightness = MonitorBrightness.Read(),
            },
            OvertrayJson.Options));
        app.MapGet("/api/media", async (ILogger<WebHost> log) => Results.Json(await NowPlaying.ReadAsync(log), OvertrayJson.Options));
        app.MapGet("/api/media/art/{key}", GetArt);
        app.MapGet("/api/system", (SystemStats stats) => Results.Json(stats.Read(), OvertrayJson.Options));
        app.MapGet("/healthz", () => Results.Ok());
    }

    private static async Task<IResult> PairAsync(
        HttpContext context,
        PairingCodes codes,
        SessionStore sessions,
        ILogger<WebHost> log)
    {
        PairRequest? request = await ReadJsonAsync<PairRequest>(context);
        if (request?.Code is null || !codes.TryConsume(request.Code))
        {
            log.LogInformation("pairing failed");
            return Results.BadRequest();
        }

        string token = sessions.CreateSession();
        context.Response.Cookies.Append(SessionAuth.CookieName, token, new CookieOptions
        {
            HttpOnly = true,
            Secure = true,
            SameSite = SameSiteMode.Strict,
            Path = "/",
            MaxAge = TimeSpan.FromDays(365),
        });

        log.LogInformation("pairing succeeded");
        return Results.NoContent();
    }

    private static IResult GetIcon(string id, HttpContext context, AppIcons icons)
    {
        if (icons.Get(id) is not { } png)
            return Results.NotFound();

        // The id stands for an app name, and the icon behind it does not change while the app runs.
        context.Response.Headers.CacheControl = "private, max-age=86400";
        return Results.Bytes(png, "image/png");
    }

    private static IResult GetArt(string key, HttpContext context)
    {
        if (NowPlaying.Art(key) is not { } art)
            return Results.NotFound();

        // The key stands for one track; a new track gets a new key.
        context.Response.Headers.CacheControl = "private, max-age=86400";
        return Results.Bytes(art.Bytes, art.Type);
    }

    private static async Task<IResult> SetDefaultAsync(HttpContext context, AudioOutputService audio)
    {
        // Application/JSON only: the browsers send it cross-origin only after a preflight,
        // which this server never approves. Together with SameSite=Strict that is the CSRF guard.
        if (!context.Request.HasJsonContentType())
            return Results.StatusCode(StatusCodes.Status415UnsupportedMediaType);

        AudioRequest? request = await ReadJsonAsync<AudioRequest>(context);
        if (string.IsNullOrEmpty(request?.DeviceId))
            return Results.BadRequest();

        return audio.SetDefault(request.DeviceId) switch
        {
            SetDefaultResult.Accepted => Results.Accepted(),
            SetDefaultResult.UnknownDevice => Results.BadRequest(),
            _ => Results.StatusCode(StatusCodes.Status503ServiceUnavailable),
        };
    }

    private static async Task<IResult> SetVolumeAsync(HttpContext context, AudioOutputService audio)
    {
        // Same CSRF guard as SetDefaultAsync: JSON only.
        if (!context.Request.HasJsonContentType())
            return Results.StatusCode(StatusCodes.Status415UnsupportedMediaType);

        VolumeRequest? request = await ReadJsonAsync<VolumeRequest>(context);
        if (request is null
            || (request.Volume is null && request.Muted is null)
            || (request.Volume is { } level && !(level >= 0 && level <= 1)))
        {
            return Results.BadRequest();
        }

        return audio.SetVolume(request.Volume, request.Muted)
            ? Results.Accepted()
            : Results.StatusCode(StatusCodes.Status503ServiceUnavailable);
    }

    private static async Task StreamAsync(HttpContext context, EventQueue queue, SseConnections connections)
    {
        HttpResponse response = context.Response;
        response.ContentType = "text/event-stream";
        response.Headers["Cache-Control"] = "no-cache";
        response.Headers["X-Accel-Buffering"] = "no";

        long? lastId = null;
        if (context.Request.Headers.TryGetValue("Last-Event-ID", out var header))
        {
            // An unreadable id counts as an unknown position: reset instead of replaying.
            lastId = long.TryParse(header.ToString(), NumberStyles.None, CultureInfo.InvariantCulture, out long parsed)
                ? parsed
                : long.MaxValue;
        }

        using Subscription subscription = queue.Subscribe(lastId);
        using SseConnections.Registration stream = connections.Register(context.RequestAborted);
        CancellationToken stop = stream.Token;

        try
        {
            // StartAsync commits the headers but Kestrel does not flush them; without the flush the
            // browser's EventSource reports "open" only at the first event or keepalive.
            await response.StartAsync(stop);
            await response.Body.FlushAsync(stop);

            if (subscription.NeedsReset)
                await WriteAsync(response, ResetEvent(queue.InstanceId), stop);

            foreach (PanelEvent replay in subscription.Replay)
                await WriteAsync(response, EventText(replay), stop);

            await PumpAsync(response, subscription, stop);
        }
        catch (OperationCanceledException)
        {
            // Request aborted, pairing revoked or the app is shutting down.
        }
    }

    private static async Task PumpAsync(HttpResponse response, Subscription subscription, CancellationToken stop)
    {
        while (true)
        {
            // Fresh source per wait: a CancelAfter timer cannot be reused after it fired.
            using var wait = CancellationTokenSource.CreateLinkedTokenSource(stop);
            wait.CancelAfter(KeepAlive);

            bool more;
            try
            {
                more = await subscription.Events.WaitToReadAsync(wait.Token);
            }
            catch (OperationCanceledException) when (!stop.IsCancellationRequested)
            {
                await WriteAsync(response, ": keepalive\n\n", stop);
                continue;
            }

            if (!more)
                return;

            while (subscription.Events.TryRead(out var evt))
                await WriteAsync(response, EventText(evt), stop);
        }
    }

    // Removes one notification from the PC's notification center; the dismissed event follows.
    private static IResult ClearNotification(long id, HttpContext context, NotificationWatcher watcher)
    {
        // Same CSRF guard as the audio endpoints: JSON only.
        if (!context.Request.HasJsonContentType())
            return Results.StatusCode(StatusCodes.Status415UnsupportedMediaType);

        return watcher.Clear(id) ? Results.NoContent() : Results.StatusCode(StatusCodes.Status503ServiceUnavailable);
    }

    // A fixed list of desktop actions; any other name is a 404.
    private static IResult PcAction(string action, HttpContext context, ILogger<WebHost> log)
    {
        Func<ILogger, bool>? run = action switch
        {
            "desktop" => DesktopActions.ToggleDesktop,
            "screen-off" => DesktopActions.ScreenOff,
            "play-pause" => DesktopActions.PlayPause,
            "next" => DesktopActions.NextTrack,
            "previous" => DesktopActions.PreviousTrack,
            _ => null,
        };
        if (run is null)
            return Results.NotFound();

        // Same CSRF guard as the audio endpoints: JSON only, which a cross-site form cannot send.
        if (!context.Request.HasJsonContentType())
            return Results.StatusCode(StatusCodes.Status415UnsupportedMediaType);

        return run(log) ? Results.NoContent() : Results.StatusCode(StatusCodes.Status503ServiceUnavailable);
    }

    // One brightness, 0..100, for every monitor that takes it over DDC/CI.
    private static async Task<IResult> SetBrightnessAsync(HttpContext context, ILogger<WebHost> log)
    {
        // Same CSRF guard as the audio endpoints: JSON only.
        if (!context.Request.HasJsonContentType())
            return Results.StatusCode(StatusCodes.Status415UnsupportedMediaType);

        BrightnessRequest? request = await ReadJsonAsync<BrightnessRequest>(context);
        if (request?.Value is not { } value || value is < 0 or > 100)
            return Results.BadRequest();

        return MonitorBrightness.Set(value, log)
            ? Results.NoContent()
            : Results.StatusCode(StatusCodes.Status503ServiceUnavailable);
    }

    // The output's peak level as 0..100, about 20 times a second while it changes. A stream of its
    // own, not events: it would push every notification out of the replay buffer in seconds.
    private static async Task MeterAsync(HttpContext context, AudioOutputService audio, SseConnections connections)
    {
        HttpResponse response = context.Response;
        response.ContentType = "text/event-stream";
        response.Headers["Cache-Control"] = "no-cache";
        response.Headers["X-Accel-Buffering"] = "no";

        using SseConnections.Registration stream = connections.Register(context.RequestAborted);
        CancellationToken stop = stream.Token;

        try
        {
            await response.StartAsync(stop);
            await response.Body.FlushAsync(stop);

            using var timer = new PeriodicTimer(MeterInterval);
            int last = -1;
            long sentAt = Environment.TickCount64;
            while (await timer.WaitForNextTickAsync(stop))
            {
                int level = (int)MathF.Round(Math.Clamp(audio.Peak(), 0, 1) * 100);
                long now = Environment.TickCount64;

                // Only changes go out, so silence costs one message and then a keepalive now and then.
                if (level != last)
                    await WriteAsync(response, string.Create(CultureInfo.InvariantCulture, $"data: {level}\n\n"), stop);
                else if (now - sentAt >= KeepAlive.TotalMilliseconds)
                    await WriteAsync(response, ": keepalive\n\n", stop);
                else
                    continue;

                last = level;
                sentAt = now;
            }
        }
        catch (OperationCanceledException)
        {
            // Page hidden or closed, pairing revoked or the app is shutting down.
        }
    }

    private static async Task WriteAsync(HttpResponse response, string text, CancellationToken stop)
    {
        await response.WriteAsync(text, stop);
        await response.Body.FlushAsync(stop);
    }

    private static string ResetEvent(string instanceId) =>
        $"event: {PanelEventTypes.Reset}\ndata: {{\"instanceId\":\"{instanceId}\"}}\n\n";

    private static string EventText(PanelEvent evt) =>
        $"id: {evt.Seq}\nevent: {evt.Type}\ndata: {SingleLine(evt.Data)}\n\n";

    // Compact JSON has no newlines; a stray one would break the SSE framing, so play it safe.
    private static string SingleLine(string data) => data.Replace("\r\n", "\n").Replace("\n", "\ndata: ");

    private static async Task<T?> ReadJsonAsync<T>(HttpContext context)
        where T : class
    {
        if (!context.Request.HasJsonContentType())
            return null;

        try
        {
            return await context.Request.ReadFromJsonAsync<T>();
        }
        catch (JsonException)
        {
            return null;
        }
    }
}

internal sealed record PairRequest(string? Code);

internal sealed record AudioRequest(string? DeviceId);

internal sealed record VolumeRequest(float? Volume, bool? Muted);

internal sealed record BrightnessRequest(int? Value);
