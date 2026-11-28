using System.Security.Claims;
using HrPayroll.BLL.Services;
using HrPayroll.BLL.Services.Interfaces;
using HrPayroll.DAL.Constants;
using HrPayroll.DAL.Data;
using HrPayroll.DAL.Entities;
using HrPayroll.DAL.Repositories;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using Xunit;

namespace HrPayroll.Tests;

public class PermissionTests
{
    private class FakeAudit : IAuditService
    {
        public List<string> Actions { get; } = new();
        public Task LogAsync(string action, string entityName, string? entityId = null, object? oldValues = null,
                             object? newValues = null, string? userId = null, string? userName = null)
        {
            Actions.Add(action);
            return Task.CompletedTask;
        }
    }

    private static (UnitOfWork Uow, PermissionService Perms, RoleService Roles, FakeAudit Audit) Create()
    {
        var db = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        var uow = new UnitOfWork(db);
        var perms = new PermissionService(uow, new MemoryCache(new MemoryCacheOptions()));
        var audit = new FakeAudit();
        return (uow, perms, new RoleService(uow, perms, audit), audit);
    }

    private static async Task SeedDefaultsAsync(UnitOfWork uow)
    {
        foreach (var (role, keys) in Permissions.Defaults)
            foreach (var key in keys)
                await uow.Repository<RolePermission>().AddAsync(new RolePermission { RoleName = role, PermissionKey = key });
        await uow.CommitAsync();
    }

    private static ClaimsPrincipal User(params string[] roles) =>
        new(new ClaimsIdentity(roles.Select(r => new Claim(ClaimTypes.Role, r)), "test"));

    [Fact]
    public async Task Anonymous_user_has_no_permissions()
    {
        var (uow, perms, _, _) = Create();
        await SeedDefaultsAsync(uow);
        Assert.False(await perms.HasPermissionAsync(new ClaimsPrincipal(new ClaimsIdentity()), Permissions.MyPayslipsView));
    }

    [Fact]
    public async Task Admin_has_every_permission_even_with_no_rows()
    {
        var (_, perms, _, _) = Create();   // nothing seeded
        foreach (var key in Permissions.All)
            Assert.True(await perms.HasPermissionAsync(User(AppRoles.Admin), key));
    }

    [Fact]
    public async Task Default_roles_match_the_plan()
    {
        var (uow, perms, _, _) = Create();
        await SeedDefaultsAsync(uow);

        // Employee: own payslips only
        Assert.True(await perms.HasPermissionAsync(User(AppRoles.Employee), Permissions.MyPayslipsView));
        Assert.False(await perms.HasPermissionAsync(User(AppRoles.Employee), Permissions.EmployeesView));
        Assert.False(await perms.HasPermissionAsync(User(AppRoles.Employee), Permissions.PayrollView));

        // Manager edits employees but cannot approve or lock payroll
        Assert.True(await perms.HasPermissionAsync(User(AppRoles.Manager), Permissions.EmployeesEdit));
        Assert.False(await perms.HasPermissionAsync(User(AppRoles.Manager), Permissions.PayrollApprove));
        Assert.False(await perms.HasPermissionAsync(User(AppRoles.Manager), Permissions.PayrollLock));

        // Accounting runs payroll but does not edit employees or see the company share
        Assert.True(await perms.HasPermissionAsync(User(AppRoles.Accounting), Permissions.PayrollApprove));
        Assert.True(await perms.HasPermissionAsync(User(AppRoles.Accounting), Permissions.MonthlyInputsEdit));
        Assert.False(await perms.HasPermissionAsync(User(AppRoles.Accounting), Permissions.EmployeesEdit));
        Assert.False(await perms.HasPermissionAsync(User(AppRoles.Accounting), Permissions.CompanyShareView));

        // Only Admin manages users, roles, company share and unlocking
        foreach (var key in new[] { Permissions.UsersManage, Permissions.RolesManage, Permissions.CompanyShareView, Permissions.PayrollUnlock })
            foreach (var role in new[] { AppRoles.Manager, AppRoles.Accounting, AppRoles.Employee })
                Assert.False(await perms.HasPermissionAsync(User(role), key), $"{role} must not have {key}");
    }

    [Fact]
    public async Task User_with_two_roles_gets_the_union()
    {
        var (uow, perms, _, _) = Create();
        await SeedDefaultsAsync(uow);
        var both = User(AppRoles.Manager, AppRoles.Accounting);
        Assert.True(await perms.HasPermissionAsync(both, Permissions.EmployeesEdit));
        Assert.True(await perms.HasPermissionAsync(both, Permissions.PayrollApprove));
    }

    [Fact]
    public async Task Saving_the_matrix_takes_effect_immediately_despite_the_cache()
    {
        var (uow, perms, roles, audit) = Create();
        await SeedDefaultsAsync(uow);
        var manager = User(AppRoles.Manager);

        Assert.False(await perms.HasPermissionAsync(manager, Permissions.UsersManage));   // fills the cache

        await roles.SaveMatrixAsync(new Dictionary<string, List<string>>
        {
            [AppRoles.Manager] = new() { Permissions.EmployeesView, Permissions.UsersManage }
        });

        Assert.True(await perms.HasPermissionAsync(manager, Permissions.UsersManage));
        Assert.False(await perms.HasPermissionAsync(manager, Permissions.EmployeesEdit));  // removed
        Assert.Contains("Update", audit.Actions);
    }

    [Fact]
    public async Task Saving_the_matrix_ignores_admin_and_unknown_keys()
    {
        var (uow, perms, roles, _) = Create();
        await SeedDefaultsAsync(uow);

        await roles.SaveMatrixAsync(new Dictionary<string, List<string>>
        {
            [AppRoles.Admin] = new(),                                           // cannot strip Admin
            [AppRoles.Employee] = new() { Permissions.MyPayslipsView, "Hacker.Everything" }
        });

        Assert.True(await perms.HasPermissionAsync(User(AppRoles.Admin), Permissions.RolesManage));
        var rows = await uow.Repository<RolePermission>().FindAsync(r => r.RoleName == AppRoles.Employee);
        Assert.Single(rows);
        Assert.Equal(Permissions.MyPayslipsView, rows[0].PermissionKey);
    }

    [Fact]
    public async Task Matrix_always_reports_admin_as_having_everything()
    {
        var (uow, _, roles, _) = Create();
        await SeedDefaultsAsync(uow);
        var matrix = await roles.GetMatrixAsync();
        Assert.Equal(Permissions.All.Length, matrix.Granted[AppRoles.Admin].Count);
        Assert.Equal(AppRoles.All.Length, matrix.Roles.Count);
    }
}
