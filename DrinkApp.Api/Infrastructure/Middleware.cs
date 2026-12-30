using System.Text.Json;

namespace DrinkApp.Api.Infrastructure;

public static class JsonErrors
{
    public static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web);

    public static Task Write(HttpContext ctx, int status, string message)
    {
        ctx.Response.StatusCode = status;
        ctx.Response.ContentType = "application/json";
        return ctx.Response.WriteAsync(JsonSerializer.Serialize(new { error = message }, Options));
    }
}

// Turns ApiException into { "error": "..." } and hides details of unexpected errors.
public class ErrorMiddleware
{
    private readonly RequestDelegate _next;
    private readonly ILogger<ErrorMiddleware> _log;
    public ErrorMiddleware(RequestDelegate next, ILogger<ErrorMiddleware> log) { _next = next; _log = log; }

    public async Task Invoke(HttpContext ctx)
    {
        try { await _next(ctx); }
        catch (ApiException e) when (!ctx.Response.HasStarted) { await JsonErrors.Write(ctx, e.Status, e.Message); }
        catch (Exception e) when (!ctx.Response.HasStarted)
        {
            _log.LogError(e, "Unhandled error on {Path}", ctx.Request.Path);
            await JsonErrors.Write(ctx, 500, "Something went wrong on our side. Please try again.");
        }
    }
}

// Every state-changing API call must carry X-Requested-With: fetch.
// A cross-site form or image cannot add a custom header, so this blocks CSRF.
public class CsrfHeaderMiddleware
{
    private static readonly HashSet<string> Safe = new(StringComparer.OrdinalIgnoreCase) { "GET", "HEAD", "OPTIONS" };
    private readonly RequestDelegate _next;
    public CsrfHeaderMiddleware(RequestDelegate next) => _next = next;

    public async Task Invoke(HttpContext ctx)
    {
        if (ctx.Request.Path.StartsWithSegments("/api") && !Safe.Contains(ctx.Request.Method)
            && ctx.Request.Headers["X-Requested-With"] != "fetch")
        {
            await JsonErrors.Write(ctx, 400, "Missing request header");
            return;
        }
        await _next(ctx);
    }
}

public class SecurityHeadersMiddleware
{
    private const string Csp = "default-src 'self'; script-src 'self'; style-src 'self' https://fonts.googleapis.com; " +
        "font-src https://fonts.gstatic.com; img-src 'self' https: data:; connect-src 'self'; " +
        "frame-ancestors 'none'; base-uri 'self'; form-action 'self'";
    private readonly RequestDelegate _next;
    public SecurityHeadersMiddleware(RequestDelegate next) => _next = next;

    public Task Invoke(HttpContext ctx)
    {
        var h = ctx.Response.Headers;
        h["X-Content-Type-Options"] = "nosniff";
        h["Referrer-Policy"] = "strict-origin-when-cross-origin";
        h["X-Frame-Options"] = "DENY";
        h["Content-Security-Policy"] = Csp;
        // Keep API answers out of Firebase Hosting's CDN and the browser cache.
        if (ctx.Request.Path.StartsWithSegments("/api")) h["Cache-Control"] = "no-store";
        return _next(ctx);
    }
}
