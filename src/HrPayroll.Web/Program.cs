using System.Globalization;
using HrPayroll.BLL.Extensions;
using HrPayroll.DAL.Abstractions;
using HrPayroll.DAL.Data;
using HrPayroll.DAL.Entities;
using HrPayroll.Web;
using HrPayroll.Web.Authorization;
using HrPayroll.Web.Security;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using HrPayroll.DAL.Extensions;
using HrPayroll.DAL.Seed;
using Microsoft.EntityFrameworkCore;
using Microsoft.AspNetCore.Localization;
using Serilog;

// Outside development the application folder is always the content root (where wwwroot and appsettings.json live),
// whatever the working directory is. Task Scheduler, a shortcut or "dotnet HrPayroll.Web.dll" from another folder
// would otherwise start the site with no CSS and none of its settings. (IIS and a Windows service already do this.)
var environmentName = Environment.GetEnvironmentVariable("ASPNETCORE_ENVIRONMENT") ?? Environment.GetEnvironmentVariable("DOTNET_ENVIRONMENT");
var builder = WebApplication.CreateBuilder(new WebApplicationOptions
{
    Args = args,
    ContentRootPath = string.Equals(environmentName, "Development", StringComparison.OrdinalIgnoreCase) ? null : AppContext.BaseDirectory
});

// Lets the same build run as a Windows service (sc create / New-Service). It does nothing when started normally,
// under IIS or from a console. As a service the working directory is C:\Windows\system32, so this also sets the
// content root to the application folder.
builder.Host.UseWindowsService();

// Logs go next to the application (or to Logging:Directory), never to the current directory: a service starts in system32.
var logDirectory = builder.Configuration["Logging:Directory"] ?? Path.Combine(AppContext.BaseDirectory, "logs");
builder.Host.UseSerilog((ctx, cfg) => cfg
    .ReadFrom.Configuration(ctx.Configuration)
    .WriteTo.Console()
    .WriteTo.File(Path.Combine(logDirectory, "hr-.log"), rollingInterval: RollingInterval.Day, retainedFileCountLimit: 60));

// Behind a reverse proxy that ends HTTPS (Hosting:BehindProxy = true) the app must trust the forwarded scheme,
// otherwise it thinks every request is plain http and HTTPS-only cookies and redirects misbehave.
// Enable it only when the proxy is the sole way to reach the app.
var behindProxy = builder.Configuration.GetValue<bool>("Hosting:BehindProxy");
if (behindProxy)
{
    // Which proxies may set X-Forwarded-*: list them in Hosting:KnownProxies (IP addresses) and/or Hosting:KnownNetworks
    // (CIDR, e.g. "10.0.0.0/8"). When neither is set the app trusts the proxy in front of it, which is only safe if the
    // app cannot be reached except through that proxy (shared IIS hosting). A warning is logged at startup in that case.
    var knownProxies = builder.Configuration.GetSection("Hosting:KnownProxies").Get<string[]>() ?? Array.Empty<string>();
    var knownNetworks = builder.Configuration.GetSection("Hosting:KnownNetworks").Get<string[]>() ?? Array.Empty<string>();
    builder.Services.Configure<Microsoft.AspNetCore.Builder.ForwardedHeadersOptions>(o =>
    {
        o.ForwardedHeaders = Microsoft.AspNetCore.HttpOverrides.ForwardedHeaders.XForwardedFor | Microsoft.AspNetCore.HttpOverrides.ForwardedHeaders.XForwardedProto;
        o.ForwardLimit = 1;   // only the hop closest to the app is believed
        if (knownProxies.Length > 0 || knownNetworks.Length > 0)
        {
            o.KnownNetworks.Clear();
            o.KnownProxies.Clear();
            foreach (var p in knownProxies) o.KnownProxies.Add(System.Net.IPAddress.Parse(p));
            foreach (var n in knownNetworks)
            {
                var parts = n.Split('/');
                o.KnownNetworks.Add(new Microsoft.AspNetCore.HttpOverrides.IPNetwork(System.Net.IPAddress.Parse(parts[0]), int.Parse(parts[1])));
            }
        }
        else
        {
            o.KnownNetworks.Clear();
            o.KnownProxies.Clear();
        }
    });
}

// Outside Development the app cannot discover the public https port from its own (possibly http-only) listener, and without
// a port UseHttpsRedirection silently does nothing, so a plain-http visit would reach the HTTPS-only cookies and fail.
// Port: Hosting:HttpsPort, else the host's HTTPS_PORT setting, else 443. Requests that are already https (directly, or
// marked so by a trusted proxy) are never redirected, so this cannot loop.
if (!builder.Environment.IsDevelopment())
    builder.Services.AddHttpsRedirection(o =>
        o.HttpsPort = builder.Configuration.GetValue<int?>("Hosting:HttpsPort")
                      ?? builder.Configuration.GetValue<int?>("HTTPS_PORT") ?? 443);

// Do not advertise the web server in a Server header
builder.WebHost.ConfigureKestrel(o => o.AddServerHeader = false);

builder.Services.AddDataAccess(builder.Configuration);
builder.Services.AddBusinessServices();

builder.Services.AddLocalization(o => o.ResourcesPath = "Resources");
builder.Services.AddControllersWithViews(o =>
        o.Filters.Add(new Microsoft.AspNetCore.Mvc.AutoValidateAntiforgeryTokenAttribute()))
    .AddViewLocalization()
    .AddDataAnnotationsLocalization(o =>
        o.DataAnnotationLocalizerProvider = (_, factory) => factory.Create(typeof(SharedResource)));

// Emit Arabic as real characters instead of &#x...; entities (smaller pages, readable view-source).
builder.Services.AddWebEncoders(o =>
    o.TextEncoderSettings = new System.Text.Encodings.Web.TextEncoderSettings(
        System.Text.Unicode.UnicodeRanges.BasicLatin, System.Text.Unicode.UnicodeRanges.Arabic));

builder.Services.AddHttpContextAccessor();
builder.Services.AddScoped<ICurrentUser, CurrentUser>();
builder.Services.AddScoped<PermissionViewHelper>();
builder.Services.AddScoped<IUserClaimsPrincipalFactory<ApplicationUser>, AppClaimsPrincipalFactory>();

// Permissions are checked per request against the cached role-permission table, so edits apply immediately.
builder.Services.AddSingleton<IAuthorizationPolicyProvider, PermissionPolicyProvider>();
builder.Services.AddScoped<IAuthorizationHandler, PermissionHandler>();

// Re-check the security stamp every minute: disabling a user or changing a role takes effect within a minute.
builder.Services.Configure<SecurityStampValidatorOptions>(o => o.ValidationInterval = TimeSpan.FromMinutes(1));

builder.Services.ConfigureApplicationCookie(o =>
{
    o.LoginPath = "/Account/Login";
    o.AccessDeniedPath = "/Account/AccessDenied";
    o.Cookie.HttpOnly = true;
    o.Cookie.SameSite = SameSiteMode.Lax;
    o.Cookie.SecurePolicy = SecurityPolicy.CookieSecure(builder.Environment);   // HTTPS-only outside development
    o.ExpireTimeSpan = TimeSpan.FromHours(8);
    o.SlidingExpiration = true;
});

// Identity messages (password rules, duplicate email...) in the user's language. Registered after AddDataAccess,
// so this replaces the default English describer.
builder.Services.AddScoped<IdentityErrorDescriber, LocalizedIdentityErrorDescriber>();

// The anti-forgery cookie follows the same HTTPS-only rule as the sign-in cookie.
builder.Services.AddAntiforgery(o =>
{
    o.Cookie.HttpOnly = true;
    o.Cookie.SecurePolicy = SecurityPolicy.CookieSecure(builder.Environment);
});

// Browsers must remember for a year that this site is HTTPS-only (sent outside development only).
builder.Services.AddHsts(o => o.MaxAge = TimeSpan.FromDays(365));

var app = builder.Build();

if (behindProxy)
{
    app.UseForwardedHeaders();   // must run before anything that looks at the scheme (redirects, cookies)
    if ((builder.Configuration.GetSection("Hosting:KnownProxies").Get<string[]>() ?? Array.Empty<string>()).Length == 0 &&
        (builder.Configuration.GetSection("Hosting:KnownNetworks").Get<string[]>() ?? Array.Empty<string>()).Length == 0)
        app.Logger.LogWarning("Hosting:BehindProxy is on and no Hosting:KnownProxies / KnownNetworks are set: X-Forwarded-* is trusted from any sender.");
}
else if (!app.Environment.IsDevelopment())
    app.Logger.LogInformation("Hosting:BehindProxy is off: the scheme comes from the connection itself. If HTTPS ends at a proxy, set Hosting:BehindProxy=true.");

app.UseSecurityHeaders();   // so even error pages and static files carry the headers

if (!app.Environment.IsDevelopment())
{
    app.UseExceptionHandler("/Home/Error");
    app.UseHsts();
}

app.UseStatusCodePagesWithReExecute("/Home/Error", "?code={0}");
app.UseHttpsRedirection();
app.UseStaticFiles();
app.UseNoStoreForDynamicPages();   // after static files: pages and downloads with salary data are never cached

var cultures = new[] { new CultureInfo("ar"), new CultureInfo("en") };
app.UseRequestLocalization(new RequestLocalizationOptions
{
    // UI language (text, direction) follows the ar/en cookie. Number and date PARSING always uses en-US
    // (dot decimal separator, Latin digits) so amounts typed or posted never depend on the user language.
    DefaultRequestCulture = new RequestCulture(culture: "en-US", uiCulture: "ar"),
    SupportedCultures = new[] { new CultureInfo("en-US") },
    SupportedUICultures = cultures
});

app.UseRouting();
app.UseAuthentication();
app.UseAuthorization();

app.MapControllerRoute("default", "{controller=Home}/{action=Index}/{id?}");

// Apply migrations automatically in Development only; production migrations are run deliberately.
if (app.Environment.IsDevelopment())
{
    using var migrationScope = app.Services.CreateScope();
    await migrationScope.ServiceProvider.GetRequiredService<AppDbContext>().Database.MigrateAsync();
}
await DbSeeder.SeedAsync(app.Services);

// Connectivity check
app.MapGet("/health/db", async (AppDbContext db) =>
    await db.Database.CanConnectAsync() ? Results.Ok("DB OK") : Results.StatusCode(503));

app.Run();
