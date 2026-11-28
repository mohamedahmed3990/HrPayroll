using HrPayroll.DAL.Constants;
using HrPayroll.DAL.Entities;
using HrPayroll.DAL.Seed;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace HrPayroll.Tests;

public class SeederTests
{
    private static Dictionary<string, string?> Admin(string email = "boss@co.test", string password = "Str0ng!Passw0rd") =>
        new() { ["Seed:AdminEmail"] = email, ["Seed:AdminPassword"] = password };

    private static Task Seed(IdentityTestWorld w) => DbSeeder.SeedAsync(w.Provider);

    [Fact]
    public async Task First_run_creates_branches_components_roles_permissions_and_the_configured_admin()
    {
        using var w = new IdentityTestWorld(Admin());
        await Seed(w);

        Assert.Equal(4, await w.Db.Branches.CountAsync());
        Assert.Equal(21, await w.Db.PayComponents.CountAsync());
        Assert.Equal(AppRoles.All.OrderBy(x => x), w.Roles.Roles.Select(r => r.Name!).AsEnumerable().OrderBy(x => x));
        Assert.Equal(Permissions.Defaults.Values.Sum(v => v.Length), await w.Db.RolePermissions.CountAsync());

        var admin = await w.Users.FindByEmailAsync("boss@co.test");
        Assert.NotNull(admin);
        Assert.True(admin!.IsActive);
        Assert.True(await w.Users.IsInRoleAsync(admin, AppRoles.Admin));
        Assert.True(await w.Users.CheckPasswordAsync(admin, "Str0ng!Passw0rd"));
    }

    [Fact]
    public async Task Seeding_is_idempotent()
    {
        using var w = new IdentityTestWorld(Admin());
        await Seed(w);
        var counts = (await w.Db.Branches.CountAsync(), await w.Db.PayComponents.CountAsync(), await w.Db.RolePermissions.CountAsync(), await w.Users.Users.CountAsync());

        await Seed(w);
        await Seed(w);

        Assert.Equal(counts, (await w.Db.Branches.CountAsync(), await w.Db.PayComponents.CountAsync(), await w.Db.RolePermissions.CountAsync(), await w.Users.Users.CountAsync()));
    }

    [Fact]
    public async Task Without_configured_credentials_no_admin_is_created()
    {
        using var w = new IdentityTestWorld();                       // nothing configured: what production looks like by default
        await Seed(w);
        Assert.Empty(await w.Users.Users.ToListAsync());
        Assert.Equal(21, await w.Db.PayComponents.CountAsync());      // the rest is still seeded

        using var half = new IdentityTestWorld(new() { ["Seed:AdminEmail"] = "a@b.test" });   // an email without a password is not enough
        await Seed(half);
        Assert.Empty(await half.Users.Users.ToListAsync());
    }

    [Fact]
    public async Task Stale_credentials_in_the_config_never_recreate_an_administrator()
    {
        using var w = new IdentityTestWorld(Admin("boss@co.test"));
        await Seed(w);

        // the administrator is renamed afterwards (or replaced by a differently named one); the old settings are still configured
        var boss = (await w.Users.FindByEmailAsync("boss@co.test"))!;
        await w.Users.SetEmailAsync(boss, "ceo@co.test");
        await w.Users.SetUserNameAsync(boss, "ceo@co.test");

        await Seed(w);

        Assert.Null(await w.Users.FindByEmailAsync("boss@co.test"));            // not re-created with the known password
        Assert.Single(await w.Users.GetUsersInRoleAsync(AppRoles.Admin));
    }

    [Fact]
    public async Task An_ordinary_user_with_the_configured_email_is_never_promoted_to_admin()
    {
        using var w = new IdentityTestWorld(Admin("someone@co.test"));
        await w.UserAsync("someone@co.test", AppRoles.Employee);

        await Seed(w);   // seeding creates the roles first (they did not exist before)

        var someone = (await w.Users.FindByEmailAsync("someone@co.test"))!;
        Assert.False(await w.Users.IsInRoleAsync(someone, AppRoles.Admin));
        Assert.Empty(await w.Users.GetUsersInRoleAsync(AppRoles.Admin));
    }

    [Fact]
    public async Task A_weak_configured_password_is_refused_and_creates_nothing()
    {
        using var w = new IdentityTestWorld(Admin(password: "abc"));
        await Seed(w);
        Assert.Empty(await w.Users.Users.ToListAsync());
    }

    [Fact]
    public async Task Permissions_edited_in_the_ui_survive_a_restart()
    {
        using var w = new IdentityTestWorld(Admin());
        await Seed(w);

        // an administrator takes Reports.View away from Manager
        var row = await w.Db.RolePermissions.SingleAsync(p => p.RoleName == AppRoles.Manager && p.PermissionKey == Permissions.ReportsView);
        w.Db.RolePermissions.Remove(row);
        await w.Db.SaveChangesAsync();

        await Seed(w);   // the app restarts

        Assert.False(await w.Db.RolePermissions.AnyAsync(p => p.RoleName == AppRoles.Manager && p.PermissionKey == Permissions.ReportsView));
    }

    [Fact]
    public async Task Edited_branch_and_component_names_are_not_overwritten_by_a_restart()
    {
        using var w = new IdentityTestWorld(Admin());
        await Seed(w);
        (await w.Db.PayComponents.SingleAsync(c => c.Code == "basic_salary")).NameEn = "Base pay";
        (await w.Db.Branches.FirstAsync()).NameEn = "Renamed branch";
        await w.Db.SaveChangesAsync();

        await Seed(w);

        Assert.Equal("Base pay", (await w.Db.PayComponents.SingleAsync(c => c.Code == "basic_salary")).NameEn);
        Assert.Contains(await w.Db.Branches.ToListAsync(), b => b.NameEn == "Renamed branch");
    }
}
