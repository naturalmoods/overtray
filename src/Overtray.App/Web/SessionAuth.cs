using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Overtray.Core.Pairing;

namespace Overtray.App.Web;

internal static class SessionAuth
{
    public const string CookieName = "overtray_session";

    public static bool IsAuthenticated(HttpContext context, SessionStore sessions) =>
        sessions.Validate(context.Request.Cookies[CookieName]);

    // Every /api endpoint needs the session cookie except pairing. "Arrived from localhost"
    // proves nothing: tailscale serve forwards every request from 127.0.0.1.
    public static void UseSessionGuard(this IApplicationBuilder app, SessionStore sessions) =>
        app.Use(async (context, next) =>
        {
            if (RequiresSession(context.Request) && !IsAuthenticated(context, sessions))
            {
                context.Response.StatusCode = StatusCodes.Status401Unauthorized;
                return;
            }

            await next();
        });

    private static bool RequiresSession(HttpRequest request) =>
        request.Path.StartsWithSegments("/api")
        && !(HttpMethods.IsPost(request.Method) && request.Path == "/api/pair");
}
