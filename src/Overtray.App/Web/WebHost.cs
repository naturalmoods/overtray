using System.Net;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Overtray.App.Windows;
using Overtray.Core.Events;
using Overtray.Core.Pairing;

namespace Overtray.App.Web;

internal sealed class WebHost : IAsyncDisposable
{
    public const int Port = 47800;

    private const long RequestBodyLimit = 16 * 1024;

    private readonly WebApplication _app;

    public WebHost(
        EventQueue queue,
        PairingCodes codes,
        SessionStore sessions,
        AudioOutputService audio,
        SseConnections connections,
        AppIcons icons,
        NotificationWatcher watcher,
        ILoggerFactory logs)
    {
        WebApplicationBuilder builder = WebApplication.CreateBuilder(new WebApplicationOptions
        {
            ContentRootPath = AppContext.BaseDirectory,
            WebRootPath = Path.Combine(AppContext.BaseDirectory, "wwwroot"),
            Args = [],
        });

        builder.Logging.ClearProviders();
        builder.Services.AddSingleton(logs);
        builder.Services.AddSingleton(queue);
        builder.Services.AddSingleton(codes);
        builder.Services.AddSingleton(sessions);
        builder.Services.AddSingleton(audio);
        builder.Services.AddSingleton(connections);
        builder.Services.AddSingleton(icons);
        builder.Services.AddSingleton(watcher);
        builder.Services.AddSingleton<SystemStats>();

        // Loopback only: tailscale serve terminates TLS and is the only way in.
        builder.WebHost.ConfigureKestrel(options =>
        {
            options.Listen(IPAddress.Loopback, Port);
            options.Limits.MaxRequestBodySize = RequestBodyLimit;
        });

        _app = builder.Build();

        _app.Use(async (context, next) =>
        {
            IHeaderDictionary headers = context.Response.Headers;
            headers["Content-Security-Policy"] = "default-src 'self'";
            headers["X-Content-Type-Options"] = "nosniff";
            headers["Referrer-Policy"] = "no-referrer";
            headers["X-Frame-Options"] = "DENY";
            // no-cache: pages and scripts revalidate (ETag) on every load, so an upgrade never runs
            // a new index.html against a heuristically cached old app.js.
            headers["Cache-Control"] = context.Request.Path.StartsWithSegments("/api") ? "no-store" : "no-cache";

            await next();
        });

        _app.UseSessionGuard(sessions);
        _app.UseStaticFiles();
        Endpoints.Map(_app);

        // Active SSE streams would otherwise hold the shutdown open until it times out.
        _app.Lifetime.ApplicationStopping.Register(connections.CancelAll);
    }

    public Task StartAsync() => _app.StartAsync();

    public Task StopAsync() => _app.StopAsync();

    public ValueTask DisposeAsync() => _app.DisposeAsync();
}
