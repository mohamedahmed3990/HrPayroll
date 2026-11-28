using HrPayroll.BLL.Dtos;
using HrPayroll.BLL.Services.Interfaces;
using HrPayroll.DAL.Constants;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace HrPayroll.Tests;

public class UserServiceTests
{
    private static UserFormDto Form(string email, string role, int? employeeId = null, string? password = "Passw0rd!x", bool active = true) =>
        new() { Email = email, FullName = "Name of " + email, Role = role, EmployeeId = employeeId, Password = password, IsActive = active };

    // ---------- create ----------

    [Fact]
    public async Task Creating_a_user_sets_role_password_and_employee_link()
    {
        using var w = new IdentityTestWorld();
        var svc = w.Get<IUserService>();
        var emp = await w.EmployeeAsync("E1");
        await w.Roles.CreateAsync(new IdentityRole(AppRoles.Employee));

        var result = await svc.CreateAsync(Form("e1@co.test", AppRoles.Employee, emp.Id));

        Assert.True(result.Succeeded, string.Join(",", result.Errors));
        var user = (await w.Users.FindByIdAsync(result.Value!))!;
        Assert.True(await w.Users.IsInRoleAsync(user, AppRoles.Employee));
        Assert.True(await w.Users.CheckPasswordAsync(user, "Passw0rd!x"));
        Assert.Equal(user.Id, (await w.Uow.Employees.GetByIdAsync(emp.Id))!.UserId);
        Assert.Contains(await w.Db.AuditLogs.ToListAsync(), a => a.Action == "Create" && a.EntityName == "User");
    }

    [Fact]
    public async Task Employee_role_needs_an_employee_and_an_employee_can_have_only_one_login()
    {
        using var w = new IdentityTestWorld();
        var svc = w.Get<IUserService>();
        await w.Roles.CreateAsync(new IdentityRole(AppRoles.Employee));
        var emp = await w.EmployeeAsync("E1");

        Assert.Contains("Err_EmployeeRequired", (await svc.CreateAsync(Form("a@co.test", AppRoles.Employee))).Errors);
        Assert.True((await svc.CreateAsync(Form("a@co.test", AppRoles.Employee, emp.Id))).Succeeded);
        Assert.Contains("Err_EmployeeTaken", (await svc.CreateAsync(Form("b@co.test", AppRoles.Employee, emp.Id))).Errors);
        Assert.Null(await w.Users.FindByEmailAsync("b@co.test"));            // the failed attempt created nothing
        Assert.Contains("Err_NotFound", (await svc.CreateAsync(Form("c@co.test", AppRoles.Employee, 99999))).Errors);
    }

    [Fact]
    public async Task Create_rejects_unknown_roles_missing_passwords_weak_passwords_and_duplicate_emails()
    {
        using var w = new IdentityTestWorld();
        var svc = w.Get<IUserService>();
        await w.Roles.CreateAsync(new IdentityRole(AppRoles.Manager));

        Assert.Contains("Err_InvalidRole", (await svc.CreateAsync(Form("a@co.test", "SuperUser"))).Errors);
        Assert.Contains("Err_Required", (await svc.CreateAsync(Form("a@co.test", AppRoles.Manager, password: null))).Errors);
        Assert.False((await svc.CreateAsync(Form("a@co.test", AppRoles.Manager, password: "abc"))).Succeeded);
        Assert.Null(await w.Users.FindByEmailAsync("a@co.test"));

        Assert.True((await svc.CreateAsync(Form("a@co.test", AppRoles.Manager))).Succeeded);
        Assert.False((await svc.CreateAsync(Form("A@CO.TEST", AppRoles.Manager))).Succeeded);   // the same email in another case
        Assert.Equal(1, await w.Users.Users.CountAsync());
    }

    // ---------- update ----------

    [Fact]
    public async Task Update_changes_profile_role_and_link_and_ends_open_sessions_when_the_role_changes()
    {
        using var w = new IdentityTestWorld();
        var svc = w.Get<IUserService>();
        var emp1 = await w.EmployeeAsync("E1");
        var emp2 = await w.EmployeeAsync("E2");
        await w.Roles.CreateAsync(new IdentityRole(AppRoles.Manager));
        await w.Roles.CreateAsync(new IdentityRole(AppRoles.Employee));
        var id = (await svc.CreateAsync(Form("u@co.test", AppRoles.Employee, emp1.Id))).Value!;
        var stamp = await w.Users.GetSecurityStampAsync((await w.Users.FindByIdAsync(id))!);

        var edit = (await svc.GetForEditAsync(id))!;
        edit.FullName = "New Name";
        edit.Email = "renamed@co.test";
        edit.Role = AppRoles.Manager;
        edit.EmployeeId = null;
        Assert.True((await svc.UpdateAsync(edit)).Succeeded);

        var user = (await w.Users.FindByIdAsync(id))!;
        Assert.Equal("New Name", user.FullName);
        Assert.Equal("renamed@co.test", user.Email);
        Assert.Equal("renamed@co.test", user.UserName);                    // the sign-in name follows the email
        Assert.Equal(new[] { AppRoles.Manager }, (await w.Users.GetRolesAsync(user)).ToArray());
        Assert.Null((await w.Uow.Employees.GetByIdAsync(emp1.Id))!.UserId); // link removed
        Assert.NotEqual(stamp, await w.Users.GetSecurityStampAsync(user));  // old sessions end

        // moving the login to another employee frees the first one
        edit = (await svc.GetForEditAsync(id))!;
        edit.Role = AppRoles.Employee; edit.EmployeeId = emp2.Id;
        Assert.True((await svc.UpdateAsync(edit)).Succeeded);
        Assert.Equal(id, (await w.Uow.Employees.GetByIdAsync(emp2.Id))!.UserId);
        Assert.Null((await w.Uow.Employees.GetByIdAsync(emp1.Id))!.UserId);
    }

    [Fact]
    public async Task The_last_active_administrator_cannot_be_demoted_or_disabled()
    {
        using var w = new IdentityTestWorld();
        var svc = w.Get<IUserService>();
        await w.Roles.CreateAsync(new IdentityRole(AppRoles.Manager));
        var admin = await w.UserAsync("root@co.test", AppRoles.Admin);

        var edit = (await svc.GetForEditAsync(admin.Id))!;
        edit.IsActive = false;
        Assert.Contains("Err_LastAdmin", (await svc.UpdateAsync(edit)).Errors);

        edit = (await svc.GetForEditAsync(admin.Id))!;
        edit.Role = AppRoles.Manager;
        Assert.Contains("Err_LastAdmin", (await svc.UpdateAsync(edit)).Errors);
        Assert.True((await w.Users.FindByIdAsync(admin.Id))!.IsActive);

        // with a second active administrator the first can be changed
        await w.UserAsync("second@co.test", AppRoles.Admin);
        edit = (await svc.GetForEditAsync(admin.Id))!;
        edit.IsActive = false;
        Assert.True((await svc.UpdateAsync(edit)).Succeeded);
    }

    [Fact]
    public async Task A_disabled_second_administrator_does_not_count_as_a_spare()
    {
        using var w = new IdentityTestWorld();
        var svc = w.Get<IUserService>();
        var admin = await w.UserAsync("root@co.test", AppRoles.Admin);
        await w.UserAsync("off@co.test", AppRoles.Admin, active: false);

        var edit = (await svc.GetForEditAsync(admin.Id))!;
        edit.IsActive = false;
        Assert.Contains("Err_LastAdmin", (await svc.UpdateAsync(edit)).Errors);
    }

    [Fact]
    public async Task Update_of_a_missing_user_or_with_a_taken_email_fails_cleanly()
    {
        using var w = new IdentityTestWorld();
        var svc = w.Get<IUserService>();
        await w.UserAsync("a@co.test", AppRoles.Manager);
        var b = await w.UserAsync("b@co.test", AppRoles.Manager);

        Assert.Contains("Err_NotFound", (await svc.UpdateAsync(new UserFormDto { Id = "nope", Email = "x@co.test", Role = AppRoles.Manager })).Errors);
        Assert.Null(await svc.GetForEditAsync("nope"));

        var edit = (await svc.GetForEditAsync(b.Id))!;
        edit.Email = "a@co.test";                                           // already used by someone else
        Assert.False((await svc.UpdateAsync(edit)).Succeeded);
    }

    // ---------- reset password ----------

    [Fact]
    public async Task Reset_password_sets_a_new_one_and_clears_a_lockout()
    {
        using var w = new IdentityTestWorld();
        var svc = w.Get<IUserService>();
        var user = await w.UserAsync("u@co.test", AppRoles.Manager);
        await w.Users.SetLockoutEndDateAsync(user, DateTimeOffset.UtcNow.AddHours(1));
        await w.Users.AccessFailedAsync(user);

        Assert.False((await svc.ResetPasswordAsync(user.Id, "abc")).Succeeded);           // weak password refused, still locked
        Assert.True(await w.Users.IsLockedOutAsync((await w.Users.FindByIdAsync(user.Id))!));

        Assert.True((await svc.ResetPasswordAsync(user.Id, "N3w!Passw0rd")).Succeeded);
        var after = (await w.Users.FindByIdAsync(user.Id))!;
        Assert.True(await w.Users.CheckPasswordAsync(after, "N3w!Passw0rd"));
        Assert.False(await w.Users.IsLockedOutAsync(after));
        Assert.Equal(0, after.AccessFailedCount);
        Assert.Contains("PasswordReset", await w.Db.AuditLogs.Select(a => a.Action).ToListAsync());
        Assert.Contains("Err_NotFound", (await svc.ResetPasswordAsync("nope", "N3w!Passw0rd")).Errors);
    }

    // ---------- list and options ----------

    [Fact]
    public async Task Listing_shows_role_employee_and_lockout_and_searches_by_name_or_email()
    {
        using var w = new IdentityTestWorld();
        var svc = w.Get<IUserService>();
        var emp = await w.EmployeeAsync("E1");
        var linked = await w.UserAsync("linked@co.test", AppRoles.Employee);
        emp.UserId = linked.Id;
        var locked = await w.UserAsync("locked@co.test", AppRoles.Manager);
        await w.Users.SetLockoutEndDateAsync(locked, DateTimeOffset.UtcNow.AddHours(1));
        await w.Db.SaveChangesAsync();

        var all = await svc.GetAllAsync(null);
        Assert.Equal(2, all.Count);
        var l = all.Single(u => u.Email == "linked@co.test");
        Assert.Equal(AppRoles.Employee, l.Role);
        Assert.Contains("E1", l.EmployeeText);
        Assert.True(all.Single(u => u.Email == "locked@co.test").IsLockedOut);
        Assert.False(l.IsLockedOut);

        Assert.Single(await svc.GetAllAsync("locked"));
        Assert.Single(await svc.GetAllAsync("linked@"));
        Assert.Empty(await svc.GetAllAsync("zzz"));
    }

    [Fact]
    public async Task Employee_options_exclude_linked_and_inactive_employees_but_keep_the_current_one()
    {
        using var w = new IdentityTestWorld();
        var svc = w.Get<IUserService>();
        var free = await w.EmployeeAsync("FREE");
        await w.EmployeeAsync("TAKEN", userId: "someone");
        await w.EmployeeAsync("OFF", active: false);
        var mine = await w.EmployeeAsync("MINE", userId: "me");

        Assert.Equal(new[] { free.Id }, (await svc.GetEmployeeOptionsAsync(null)).Select(o => o.Id).ToArray());
        Assert.Equal(new[] { free.Id, mine.Id }.OrderBy(x => x), (await svc.GetEmployeeOptionsAsync(mine.Id)).Select(o => o.Id).OrderBy(x => x));
    }
}
