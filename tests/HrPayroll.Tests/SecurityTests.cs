using HrPayroll.Web;
using HrPayroll.Web.Security;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Localization;
using Xunit;

namespace HrPayroll.Tests;

public class SecurityTests
{
    private sealed class Env : IHostEnvironment
    {
        public Env(string name) => EnvironmentName = name;
        public string EnvironmentName { get; set; }
        public string ApplicationName { get; set; } = "t";
        public string ContentRootPath { get; set; } = "";
        public IFileProvider ContentRootFileProvider { get; set; } = null!;
    }

    // ---------- cookies ----------

    [Theory]
    [InlineData("Production")]
    [InlineData("Staging")]
    [InlineData("anything-else")]
    public void Cookies_are_https_only_outside_development(string environment) =>
        Assert.Equal(CookieSecurePolicy.Always, SecurityPolicy.CookieSecure(new Env(environment)));

    [Fact]
    public void Development_may_use_plain_http_because_that_is_how_it_runs_locally() =>
        Assert.Equal(CookieSecurePolicy.SameAsRequest, SecurityPolicy.CookieSecure(new Env("Development")));

    // ---------- headers ----------

    [Fact]
    public void Standard_hardening_headers_are_defined()
    {
        var h = SecurityPolicy.Headers;
        Assert.Equal("nosniff", h["X-Content-Type-Options"]);
        Assert.Equal("DENY", h["X-Frame-Options"]);
        Assert.Equal("strict-origin-when-cross-origin", h["Referrer-Policy"]);
        Assert.Contains("camera=()", h["Permissions-Policy"]);
    }

    [Fact]
    public void Content_security_policy_blocks_foreign_content_framing_and_plugins()
    {
        var csp = SecurityPolicy.Headers["Content-Security-Policy"];
        Assert.Contains("default-src 'self'", csp);          // nothing is loaded from another site
        Assert.Contains("frame-ancestors 'none'", csp);       // cannot be embedded in someone else's page
        Assert.Contains("object-src 'none'", csp);
        Assert.Contains("base-uri 'self'", csp);
        Assert.Contains("form-action 'self'", csp);           // forms can only post back to this site
        Assert.DoesNotContain("*", csp.Replace("'self'", ""));  // no wildcard sources
        Assert.DoesNotContain("http:", csp);
    }

    [Fact]
    public void Cache_policy_forbids_storing_pages_with_salary_data()
    {
        Assert.Contains("no-store", SecurityPolicy.NoStore);
        Assert.Contains("no-cache", SecurityPolicy.NoStore);
    }

    [Fact]
    public async Task Middleware_sets_the_headers_and_does_not_overwrite_an_actions_own_cache_header()
    {
        // A real (in-memory) server running the same two middleware pieces in the same order as Program.cs:
        // security headers first, then (after static files) the no-store rule.
        using var host = await new HostBuilder().ConfigureWebHost(web => web.UseTestServer().Configure(app =>
        {
            app.UseSecurityHeaders();
            app.Map("/static", s => s.Run(c => c.Response.WriteAsync("css")));   // stands in for static files: short-circuits before no-store
            app.UseNoStoreForDynamicPages();
            app.Map("/page", p => p.Run(c => c.Response.WriteAsync("page")));
            app.Map("/own", p => p.Run(c => { c.Response.Headers["Cache-Control"] = "private, max-age=60"; return c.Response.WriteAsync("own"); }));
        })).StartAsync();
        var client = host.GetTestClient();

        var page = await client.GetAsync("/page");
        Assert.Equal("nosniff", page.Headers.GetValues("X-Content-Type-Options").Single());
        Assert.Equal("DENY", page.Headers.GetValues("X-Frame-Options").Single());
        Assert.Contains("frame-ancestors 'none'", page.Headers.GetValues("Content-Security-Policy").Single());
        Assert.True(page.Headers.CacheControl!.NoStore);                      // pages with salary data are never cached
        Assert.True(page.Headers.CacheControl.NoCache);
        Assert.Equal("no-cache", page.Headers.Pragma.ToString());

        var own = await client.GetAsync("/own");
        // an action that chose its own policy keeps it (the parser lists directives in its own order, so compare the meaning)
        Assert.True(own.Headers.CacheControl!.Private);
        Assert.Equal(TimeSpan.FromSeconds(60), own.Headers.CacheControl.MaxAge);
        Assert.False(own.Headers.CacheControl.NoStore);
        Assert.Equal("nosniff", own.Headers.GetValues("X-Content-Type-Options").Single());

        var stat = await client.GetAsync("/static");
        Assert.Equal("nosniff", stat.Headers.GetValues("X-Content-Type-Options").Single());   // static files still get the headers...
        Assert.Null(stat.Headers.CacheControl);                                                // ...but stay cacheable
    }

    // ---------- Identity messages ----------

    private sealed class FakeLocalizer : IStringLocalizer<SharedResource>
    {
        public LocalizedString this[string name] => new(name, "[" + name + "]");
        public LocalizedString this[string name, params object[] arguments] => new(name, "[" + name + ":" + string.Join(",", arguments) + "]");
        public IEnumerable<LocalizedString> GetAllStrings(bool includeParentCultures) => Enumerable.Empty<LocalizedString>();
    }

    [Fact]
    public void Identity_errors_keep_their_codes_and_take_their_text_from_the_resources()
    {
        var d = new LocalizedIdentityErrorDescriber(new FakeLocalizer());
        var plain = new IdentityErrorDescriber();

        var tooShort = d.PasswordTooShort(8);
        Assert.Equal(plain.PasswordTooShort(8).Code, tooShort.Code);               // code unchanged: callers can still branch on it
        Assert.Equal("[Id.PasswordTooShort:8]", tooShort.Description);             // the number goes into the translated text

        Assert.Equal("[Id.PasswordRequiresDigit]", d.PasswordRequiresDigit().Description);
        Assert.Equal("[Id.PasswordRequiresLower]", d.PasswordRequiresLower().Description);
        Assert.Equal("[Id.PasswordRequiresUpper]", d.PasswordRequiresUpper().Description);
        Assert.Equal("[Id.PasswordRequiresNonAlphanumeric]", d.PasswordRequiresNonAlphanumeric().Description);
        Assert.Equal("[Id.PasswordRequiresUniqueChars:4]", d.PasswordRequiresUniqueChars(4).Description);
        Assert.Equal("[Id.PasswordMismatch]", d.PasswordMismatch().Description);
        Assert.Equal("[Id.DuplicateEmail:a@b.c]", d.DuplicateEmail("a@b.c").Description);
        Assert.Equal("[Id.DuplicateUserName:bob]", d.DuplicateUserName("bob").Description);
        Assert.Equal("[Id.InvalidEmail:x]", d.InvalidEmail("x").Description);
        Assert.Equal("[Id.InvalidUserName:y]", d.InvalidUserName("y").Description);
        Assert.Equal("[Id.DefaultError]", d.DefaultError().Description);
        Assert.Equal("[Id.ConcurrencyFailure]", d.ConcurrencyFailure().Description);
        Assert.Equal(plain.DuplicateEmail("a@b.c").Code, d.DuplicateEmail("a@b.c").Code);
        Assert.Equal(plain.PasswordRequiresDigit().Code, d.PasswordRequiresDigit().Code);
    }

    // ---------- every state-changing action is protected ----------

    [Fact]
    public void No_action_opts_out_of_anti_forgery_validation()
    {
        // The app adds AutoValidateAntiforgeryToken globally; this makes sure nobody switches it off for one action.
        var optedOut = typeof(SharedResource).Assembly.GetTypes()
            .Where(t => typeof(Microsoft.AspNetCore.Mvc.ControllerBase).IsAssignableFrom(t))
            .SelectMany(t => t.GetCustomAttributes(typeof(Microsoft.AspNetCore.Mvc.IgnoreAntiforgeryTokenAttribute), true).Select(_ => t.Name)
                .Concat(t.GetMethods().Where(m => m.GetCustomAttributes(typeof(Microsoft.AspNetCore.Mvc.IgnoreAntiforgeryTokenAttribute), true).Any()).Select(m => t.Name + "." + m.Name)))
            .ToList();
        Assert.True(optedOut.Count == 0, "Opted out of anti-forgery: " + string.Join(", ", optedOut));
    }

    [Fact]
    public void Every_post_action_is_behind_a_login_or_a_permission()
    {
        // Anonymous POSTs allowed on purpose: sign-in and the language switch. Anything else must require authorization.
        var anonymousOk = new HashSet<string> { "AccountController.Login", "CultureController.Set" };
        var unprotected = new List<string>();

        foreach (var type in typeof(SharedResource).Assembly.GetTypes().Where(t => typeof(Microsoft.AspNetCore.Mvc.Controller).IsAssignableFrom(t) && !t.IsAbstract))
        {
            var controllerAuth = type.GetCustomAttributes(true).OfType<Microsoft.AspNetCore.Authorization.IAuthorizeData>().Any();
            foreach (var m in type.GetMethods().Where(m => m.DeclaringType == type && m.IsPublic))
            {
                var posts = m.GetCustomAttributes(true).OfType<Microsoft.AspNetCore.Mvc.HttpPostAttribute>().Any();
                if (!posts) continue;
                var methodAuth = m.GetCustomAttributes(true).OfType<Microsoft.AspNetCore.Authorization.IAuthorizeData>().Any();
                if (!controllerAuth && !methodAuth && !anonymousOk.Contains(type.Name + "." + m.Name)) unprotected.Add(type.Name + "." + m.Name);
            }
        }
        Assert.True(unprotected.Count == 0, "POST actions without [Authorize] or a permission: " + string.Join(", ", unprotected));
    }
}
