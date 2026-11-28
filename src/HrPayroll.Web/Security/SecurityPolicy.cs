using Microsoft.AspNetCore.Http;

namespace HrPayroll.Web.Security;

/// <summary>The application's security settings in one place, so they can be read, tested and changed together.</summary>
public static class SecurityPolicy
{
    /// <summary>
    /// Cookies are HTTPS-only everywhere except local development (where the site runs over plain http).
    /// A payroll session cookie must never travel over an unencrypted connection in production.
    /// </summary>
    public static CookieSecurePolicy CookieSecure(IHostEnvironment env) =>
        env.IsDevelopment() ? CookieSecurePolicy.SameAsRequest : CookieSecurePolicy.Always;

    /// <summary>Headers added to every response.</summary>
    public static IReadOnlyDictionary<string, string> Headers { get; } = new Dictionary<string, string>
    {
        ["X-Content-Type-Options"] = "nosniff",
        ["X-Frame-Options"] = "DENY",
        ["Referrer-Policy"] = "strict-origin-when-cross-origin",
        ["Permissions-Policy"] = "camera=(), microphone=(), geolocation=(), payment=(), usb=()",
        // Everything is served from this site (Bootstrap and jQuery are local files). Inline script and style are still
        // allowed because the views use small inline handlers; everything else is locked down: no foreign scripts or
        // frames, no plugins, forms can only post back to this site.
        ["Content-Security-Policy"] =
            "default-src 'self'; img-src 'self' data:; style-src 'self' 'unsafe-inline'; script-src 'self' 'unsafe-inline'; " +
            "frame-ancestors 'none'; base-uri 'self'; form-action 'self'; object-src 'none'"
    };

    /// <summary>Pages and downloads hold salary data: browsers and proxies must not keep a copy (the back button after sign-out).</summary>
    public const string NoStore = "no-store, no-cache, max-age=0";
}

public static class SecurityPipelineExtensions
{
    /// <summary>Security headers on every response, including static files. Place it first in the pipeline.</summary>
    public static IApplicationBuilder UseSecurityHeaders(this IApplicationBuilder app) =>
        app.Use(async (context, next) =>
        {
            context.Response.OnStarting(() =>
            {
                foreach (var (name, value) in SecurityPolicy.Headers) context.Response.Headers[name] = value;
                return Task.CompletedTask;
            });
            await next();
        });

    /// <summary>
    /// No-store caching for everything that reaches MVC (pages, downloads). Place it AFTER static files, which short-circuit
    /// before it and stay cacheable. An action that sets its own Cache-Control keeps it.
    /// </summary>
    public static IApplicationBuilder UseNoStoreForDynamicPages(this IApplicationBuilder app) =>
        app.Use(async (context, next) =>
        {
            context.Response.OnStarting(() =>
            {
                if (!context.Response.Headers.ContainsKey("Cache-Control"))
                {
                    context.Response.Headers["Cache-Control"] = SecurityPolicy.NoStore;
                    context.Response.Headers["Pragma"] = "no-cache";
                }
                return Task.CompletedTask;
            });
            await next();
        });
}
