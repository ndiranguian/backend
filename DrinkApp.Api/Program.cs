using System.Security.Claims;
using System.Threading.RateLimiting;
using DrinkApp.Api.Data;
using DrinkApp.Api.Infrastructure;
using DrinkApp.Api.Services;
using Google.Api.Gax;
using Google.Cloud.Firestore;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.FileProviders;

var builder = WebApplication.CreateBuilder(args);
var config = builder.Configuration;
var behindProxy = config.GetValue<bool>("Hosting:BehindProxy");

// ---------- Services ----------
builder.Services.Configure<ShopOptions>(config.GetSection("Shop"));
builder.Services.AddSingleton<ShopRules>();
builder.Services.AddMemoryCache();

// Firestore. On Google Cloud (Cloud Run) credentials are picked up automatically.
// On your own computer use `gcloud auth application-default login`, or the Firestore emulator
// (set FIRESTORE_EMULATOR_HOST). Never put a service-account key file in the project.
var projectId = config["Firebase:ProjectId"];
if (string.IsNullOrWhiteSpace(projectId))
    throw new InvalidOperationException("Missing Firebase:ProjectId. Set it in user secrets or the environment. See backend/README.md.");
// EmulatorOrProduction: use the local emulator when FIRESTORE_EMULATOR_HOST is set, otherwise the real Firestore.
builder.Services.AddSingleton(_ => new FirestoreDbBuilder
{
    ProjectId = projectId!,
    EmulatorDetection = EmulatorDetection.EmulatorOrProduction
}.Build());
builder.Services.AddSingleton<Store>();
builder.Services.AddSingleton<UserService>();
builder.Services.AddSingleton<CatalogService>();
builder.Services.AddSingleton<VisitService>();
builder.Services.AddSingleton<OrderService>();
builder.Services.AddSingleton<FeedService>();
builder.Services.AddSingleton<AnalyticsService>();

// The cookie is named __session because Firebase Hosting removes every other cookie
// before it forwards a request to Cloud Run.
builder.Services.AddAuthentication(CookieAuthenticationDefaults.AuthenticationScheme).AddCookie(o =>
{
    o.Cookie.Name = "__session";
    o.Cookie.HttpOnly = true;
    o.Cookie.SameSite = SameSiteMode.Lax;
    o.Cookie.SecurePolicy = CookieSecurePolicy.Always;
    o.ExpireTimeSpan = TimeSpan.FromDays(14);
    o.SlidingExpiration = true;
    // API callers get JSON, never a redirect to a login page.
    o.Events.OnRedirectToLogin = ctx => JsonErrors.Write(ctx.HttpContext, 401, "Sign in required");
    o.Events.OnRedirectToAccessDenied = ctx => JsonErrors.Write(ctx.HttpContext, 403, "Not allowed");
    // On every request, check the account still exists, is switched on and has not changed role or password.
    o.Events.OnValidatePrincipal = async ctx =>
    {
        var id = ctx.Principal?.FindFirstValue(ClaimTypes.NameIdentifier);
        var users = ctx.HttpContext.RequestServices.GetRequiredService<UserService>();
        var user = id == null ? null : await users.FindCachedAsync(id);
        var ok = user != null && user.IsActive
            && ctx.Principal!.FindFirstValue("sv") == user.SessionVersion.ToString()
            && ctx.Principal.FindFirstValue(ClaimTypes.Role) == user.Role;
        if (!ok)
        {
            ctx.RejectPrincipal();
            await ctx.HttpContext.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
        }
    };
});

builder.Services.AddAuthorization(o =>
{
    o.AddPolicy("StaffOrAdmin", p => p.RequireRole("Admin", "Staff"));
    o.AddPolicy("AdminOnly", p => p.RequireRole("Admin"));
});

builder.Services.AddControllers().ConfigureApiBehaviorOptions(o =>
{
    o.InvalidModelStateResponseFactory = _ =>
        new BadRequestObjectResult(new { error = "The request was not valid. Check the details and try again." });
});

static RateLimitPartition<string> PerIp(HttpContext ctx, int limit) =>
    RateLimitPartition.GetFixedWindowLimiter(ctx.Connection.RemoteIpAddress?.ToString() ?? "unknown",
        _ => new FixedWindowRateLimiterOptions { PermitLimit = limit, Window = TimeSpan.FromMinutes(1), QueueLimit = 0 });

builder.Services.AddRateLimiter(o =>
{
    o.RejectionStatusCode = 429;
    o.AddPolicy("auth", ctx => PerIp(ctx, 10));
    o.AddPolicy("lookup", ctx => PerIp(ctx, 20));
    o.AddPolicy("visit", ctx => PerIp(ctx, 60));
    o.OnRejected = (ctx, _) => new ValueTask(JsonErrors.Write(ctx.HttpContext, 429, "Too many requests. Try again in a minute."));
});

// Turn on when the app runs behind Firebase Hosting / Cloud Run (or any reverse proxy you control),
// so it sees the real https address and visitor IP. Leave off on your own computer.
if (behindProxy)
{
    builder.Services.Configure<ForwardedHeadersOptions>(o =>
    {
        o.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
        o.KnownNetworks.Clear();
        o.KnownProxies.Clear();
    });
}

var app = builder.Build();

// ---------- Seed ----------
using (var scope = app.Services.CreateScope())
{
    try { await DbSeeder.SeedAsync(scope.ServiceProvider); }
    catch (Exception e)
    {
        app.Logger.LogError(e, "Seeding failed. Is Firestore created and are your Google credentials set up? See README.md.");
    }
}

// ---------- Pipeline ----------
if (behindProxy) app.UseForwardedHeaders();
else app.UseHttpsRedirection();   // behind a proxy, the proxy already handles https
if (!app.Environment.IsDevelopment()) app.UseHsts();
app.UseMiddleware<SecurityHeadersMiddleware>();
app.UseMiddleware<ErrorMiddleware>();

// Serve the front end from the sibling "frontend" folder, or wwwroot when that folder is missing.
var frontendPath = Path.GetFullPath(Path.Combine(app.Environment.ContentRootPath, config["Frontend:Path"] ?? "../../frontend"));
IFileProvider files;
if (Directory.Exists(frontendPath)) files = new PhysicalFileProvider(frontendPath);
else
{
    app.Logger.LogWarning("Frontend folder not found at {Path}. Serving wwwroot instead.", frontendPath);
    Directory.CreateDirectory(Path.Combine(app.Environment.ContentRootPath, "wwwroot"));
    files = new PhysicalFileProvider(Path.Combine(app.Environment.ContentRootPath, "wwwroot"));
}
app.UseDefaultFiles(new DefaultFilesOptions { FileProvider = files });
app.UseStaticFiles(new StaticFileOptions { FileProvider = files });

app.UseRouting();
app.UseRateLimiter();
app.UseMiddleware<CsrfHeaderMiddleware>();
app.UseAuthentication();
app.UseAuthorization();
app.MapControllers();
// Unknown /api paths get JSON, not an HTML page.
app.MapFallback("/api/{**rest}", ctx => JsonErrors.Write(ctx, 404, "Not found"));

app.Run();
