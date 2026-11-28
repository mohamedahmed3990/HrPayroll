using HrPayroll.BLL.Dtos;
using HrPayroll.BLL.Services.Interfaces;
using HrPayroll.DAL.Constants;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace HrPayroll.Tests;

public class AccountServiceTests
{
    private const string Email = "worker@co.test";
    private const string Password = "Passw0rd!x";

    private static async Task<(IdentityTestWorld W, IAccountService Svc)> CreateAsync(bool active = true)
    {
        var w = new IdentityTestWorld();
        await w.UserAsync(Email, AppRoles.Employee, Password, active);
        return (w, w.Get<IAccountService>());
    }

    private static async Task<List<string>> AuditActions(IdentityTestWorld w) =>
        await w.Db.AuditLogs.OrderBy(a => a.Id).Select(a => a.Action).ToListAsync();

    [Fact]
    public async Task Correct_credentials_sign_in_and_set_the_session_cookie()
    {
        var (w, svc) = await CreateAsync();
        using (w)
        {
            Assert.Equal(LoginStatus.Success, await svc.LoginAsync(Email, Password, rememberMe: false));

            Assert.Contains(".AspNetCore.Identity.Application", w.HttpContext.Response.Headers.SetCookie.ToString());
            Assert.Contains("Login", await AuditActions(w));
        }
    }

    [Fact]
    public async Task Unknown_email_and_wrong_password_look_exactly_the_same()
    {
        var (w, svc) = await CreateAsync();
        using (w)
        {
            var unknown = await svc.LoginAsync("nobody@co.test", Password, false);
            var wrong = await svc.LoginAsync(Email, "Wr0ng!Password", false);

            Assert.Equal(LoginStatus.InvalidCredentials, unknown);
            Assert.Equal(unknown, wrong);                               // no way to tell which emails exist
            Assert.DoesNotContain(".AspNetCore.Identity.Application", w.HttpContext.Response.Headers.SetCookie.ToString());
            Assert.Equal(new[] { "LoginFailed", "LoginFailed" }, await AuditActions(w));
        }
    }

    [Fact]
    public async Task Five_wrong_passwords_lock_the_account_even_against_the_right_password()
    {
        var (w, svc) = await CreateAsync();
        using (w)
        {
            for (var i = 0; i < 4; i++) Assert.Equal(LoginStatus.InvalidCredentials, await svc.LoginAsync(Email, "bad-" + i, false));
            // the fifth wrong attempt trips the lock
            Assert.Equal(LoginStatus.LockedOut, await svc.LoginAsync(Email, "bad-5", false));

            Assert.Equal(LoginStatus.LockedOut, await svc.LoginAsync(Email, Password, false));   // the correct password no longer helps
            Assert.Contains("LoginLockedOut", await AuditActions(w));
        }
    }

    [Fact]
    public async Task A_successful_login_resets_the_failure_counter()
    {
        var (w, svc) = await CreateAsync();
        using (w)
        {
            for (var i = 0; i < 4; i++) await svc.LoginAsync(Email, "bad-" + i, false);
            Assert.Equal(LoginStatus.Success, await svc.LoginAsync(Email, Password, false));

            // four more failures are again below the limit of five
            for (var i = 0; i < 4; i++) Assert.Equal(LoginStatus.InvalidCredentials, await svc.LoginAsync(Email, "bad-" + i, false));
            Assert.Equal(LoginStatus.Success, await svc.LoginAsync(Email, Password, false));
        }
    }

    [Fact]
    public async Task A_disabled_account_is_refused_without_a_cookie_but_only_to_someone_who_knows_the_password()
    {
        var (w, svc) = await CreateAsync(active: false);
        using (w)
        {
            // wrong password: indistinguishable from any other failure, so an outsider cannot learn the account is disabled
            Assert.Equal(LoginStatus.InvalidCredentials, await svc.LoginAsync(Email, "Wr0ng!Password", false));
            // right password: told it is disabled, and no session is created
            Assert.Equal(LoginStatus.Inactive, await svc.LoginAsync(Email, Password, false));
            Assert.DoesNotContain(".AspNetCore.Identity.Application", w.HttpContext.Response.Headers.SetCookie.ToString());
            Assert.Contains("LoginBlockedInactive", await AuditActions(w));
        }
    }

    [Fact]
    public async Task Email_lookup_ignores_letter_case()
    {
        var (w, svc) = await CreateAsync();
        using (w) Assert.Equal(LoginStatus.Success, await svc.LoginAsync(Email.ToUpperInvariant(), Password, false));
    }

    // ---------- change password ----------

    [Fact]
    public async Task Changing_the_password_needs_the_current_one_and_a_strong_new_one()
    {
        var (w, svc) = await CreateAsync();
        using (w)
        {
            var id = (await w.Users.FindByEmailAsync(Email))!.Id;

            Assert.False((await svc.ChangePasswordAsync(id, "Wr0ng!Password", "N3w!Passw0rd")).Succeeded);   // wrong current password
            Assert.False((await svc.ChangePasswordAsync(id, Password, "short")).Succeeded);                    // breaks the password rules
            Assert.False((await svc.ChangePasswordAsync("unknown-id", Password, "N3w!Passw0rd")).Succeeded);
            Assert.Contains("Err_NotFound", (await svc.ChangePasswordAsync("unknown-id", Password, "N3w!Passw0rd")).Errors);

            Assert.True((await svc.ChangePasswordAsync(id, Password, "N3w!Passw0rd")).Succeeded);
            Assert.Equal(LoginStatus.InvalidCredentials, await svc.LoginAsync(Email, Password, false));        // the old one stops working
            Assert.Equal(LoginStatus.Success, await svc.LoginAsync(Email, "N3w!Passw0rd", false));
            Assert.Contains("PasswordChanged", await AuditActions(w));
        }
    }
}
