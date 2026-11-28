using HrPayroll.BLL.Dtos;
using HrPayroll.BLL.Services;
using HrPayroll.BLL.Services.Interfaces;
using HrPayroll.DAL.Constants;
using HrPayroll.DAL.Data;
using HrPayroll.DAL.Entities;
using HrPayroll.DAL.Repositories;
using HrPayroll.DAL.Repositories.Interfaces;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace HrPayroll.Tests;

/// <summary>The audit trail (what is written and how it is read) and the rule that a deactivated employee loses their login.</summary>
public class AuditAndLoginPolicyTests
{
    // A real Identity setup on an in-memory database (UserManager is needed for the login rules).
    private sealed class World : IDisposable
    {
        public ServiceProvider Provider { get; }
        public IServiceScope Scope { get; }
        public AppDbContext Db => Scope.ServiceProvider.GetRequiredService<AppDbContext>();
        public UserManager<ApplicationUser> Users => Scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        public IEmployeeService Employees => Scope.ServiceProvider.GetRequiredService<IEmployeeService>();
        public IUnitOfWork Uow => Scope.ServiceProvider.GetRequiredService<IUnitOfWork>();

        public World()
        {
            var name = Guid.NewGuid().ToString();
            var services = new ServiceCollection();
            services.AddLogging();
            services.AddDbContext<AppDbContext>(o => o.UseInMemoryDatabase(name));
            services.AddIdentityCore<ApplicationUser>(o => { o.Password.RequireNonAlphanumeric = false; })
                    .AddRoles<IdentityRole>().AddEntityFrameworkStores<AppDbContext>();
            services.AddScoped<IUnitOfWork, UnitOfWork>();
            services.AddScoped<IAuditService, AuditService>();
            services.AddScoped<IUserService, UserService>();
            services.AddScoped<IEmployeeService, EmployeeService>();
            services.AddScoped<IAuditQueryService, AuditQueryService>();
            Provider = services.BuildServiceProvider();
            Scope = Provider.CreateScope();
        }

        public void Dispose() { Scope.Dispose(); Provider.Dispose(); }

        public async Task<int> BranchAsync()
        {
            var b = new Branch { NameAr = "فرع", NameEn = "Branch" };
            Db.Branches.Add(b);
            await Db.SaveChangesAsync();
            return b.Id;
        }

        /// <summary>An employee linked to a new login with the given role.</summary>
        public async Task<(Employee Emp, ApplicationUser User)> EmployeeWithLoginAsync(string code, string role)
        {
            var roles = Scope.ServiceProvider.GetRequiredService<RoleManager<IdentityRole>>();
            if (!await roles.RoleExistsAsync(role)) await roles.CreateAsync(new IdentityRole(role));

            var user = new ApplicationUser { UserName = code + "@t", Email = code + "@t", FullName = code, IsActive = true };
            var created = await Users.CreateAsync(user, "Passw0rd!x");
            Assert.True(created.Succeeded, string.Join(",", created.Errors.Select(e => e.Description)));
            await Users.AddToRoleAsync(user, role);

            var emp = new Employee { Code = code, NameAr = "x", BranchId = await BranchAsync(), HireDate = new DateTime(2020, 1, 1), UserId = user.Id };
            Db.Employees.Add(emp);
            await Db.SaveChangesAsync();
            return (emp, user);
        }

        public async Task<bool> LoginActiveAsync(string userId) => (await Users.FindByIdAsync(userId))!.IsActive;
    }

    // =====================================================================================
    // A deactivated employee loses their login
    // =====================================================================================

    [Fact]
    public async Task Deactivating_an_employee_disables_their_login_and_ends_their_sessions()
    {
        using var w = new World();
        var (emp, user) = await w.EmployeeWithLoginAsync("E1", AppRoles.Employee);
        var stampBefore = await w.Users.GetSecurityStampAsync(user);

        Assert.True((await w.Employees.SetActiveAsync(emp.Id, false)).Succeeded);

        Assert.False(await w.LoginActiveAsync(user.Id));
        Assert.NotEqual(stampBefore, await w.Users.GetSecurityStampAsync((await w.Users.FindByIdAsync(user.Id))!));   // open sessions die
        Assert.Contains(await w.Db.AuditLogs.ToListAsync(), a => a.Action == "DisableLogin" && a.NewValues!.Contains("E1"));
    }

    [Fact]
    public async Task Reactivating_the_employee_does_not_switch_the_login_back_on()
    {
        using var w = new World();
        var (emp, user) = await w.EmployeeWithLoginAsync("E1", AppRoles.Employee);
        await w.Employees.SetActiveAsync(emp.Id, false);

        await w.Employees.SetActiveAsync(emp.Id, true);

        Assert.True((await w.Uow.Employees.GetByIdAsync(emp.Id))!.IsActive);
        Assert.False(await w.LoginActiveAsync(user.Id));      // the administrator re-enables the login on purpose
    }

    [Fact]
    public async Task Switching_the_active_flag_off_through_the_edit_form_has_the_same_effect()
    {
        using var w = new World();
        var (emp, user) = await w.EmployeeWithLoginAsync("E1", AppRoles.Employee);
        var form = (await w.Employees.GetForEditAsync(emp.Id))!;
        form.IsActive = false;

        Assert.True((await w.Employees.UpdateAsync(form)).Succeeded);

        Assert.False(await w.LoginActiveAsync(user.Id));
    }

    [Fact]
    public async Task Editing_an_employee_who_stays_active_never_touches_the_login()
    {
        using var w = new World();
        var (emp, user) = await w.EmployeeWithLoginAsync("E1", AppRoles.Employee);
        var form = (await w.Employees.GetForEditAsync(emp.Id))!;
        form.NameAr = "اسم جديد";
        await w.Employees.UpdateAsync(form);
        Assert.True(await w.LoginActiveAsync(user.Id));
        Assert.DoesNotContain(await w.Db.AuditLogs.ToListAsync(), a => a.Action == "DisableLogin");
    }

    [Fact]
    public async Task The_last_active_administrator_is_never_locked_out_but_another_admin_can_be_disabled()
    {
        using var w = new World();
        var (empA, userA) = await w.EmployeeWithLoginAsync("ADM1", AppRoles.Admin);

        await w.Employees.SetActiveAsync(empA.Id, false);                     // employee off, but they are the only admin
        Assert.True((await w.Uow.Employees.GetByIdAsync(empA.Id))!.IsActive == false);
        Assert.True(await w.LoginActiveAsync(userA.Id));                      // the login stays: nobody can be locked out of the system

        var (empB, userB) = await w.EmployeeWithLoginAsync("ADM2", AppRoles.Admin);
        await w.Employees.SetActiveAsync(empB.Id, false);                     // now there is another active admin (ADM1)
        Assert.False(await w.LoginActiveAsync(userB.Id));
        Assert.True(await w.LoginActiveAsync(userA.Id));
    }

    [Fact]
    public async Task Employees_without_a_login_and_repeated_deactivation_are_harmless()
    {
        using var w = new World();
        var emp = new Employee { Code = "NOLOGIN", NameAr = "x", BranchId = await w.BranchAsync(), HireDate = DateTime.Today };
        w.Db.Employees.Add(emp);
        await w.Db.SaveChangesAsync();

        Assert.True((await w.Employees.SetActiveAsync(emp.Id, false)).Succeeded);
        Assert.True((await w.Employees.SetActiveAsync(emp.Id, false)).Succeeded);     // already inactive: nothing happens
        Assert.DoesNotContain(await w.Db.AuditLogs.ToListAsync(), a => a.Action == "DisableLogin");

        var users = w.Scope.ServiceProvider.GetRequiredService<IUserService>();
        Assert.True((await users.DisableLoginAsync("does-not-exist", "x")).Succeeded);   // unknown user: no-op, no error
    }

    // =====================================================================================
    // Audit trail
    // =====================================================================================

    private static async Task Seed(World w)
    {
        var audit = w.Scope.ServiceProvider.GetRequiredService<IAuditService>();
        await audit.LogAsync("Create", "Employee", "5", newValues: new { Code = "E5", NameAr = "موظف خمسة" }, userName: "admin@x");
        await audit.LogAsync("Update", "Employee", "5", new { InsuredSalary = 100 }, new { InsuredSalary = 200 }, userName: "manager@x");
        await audit.LogAsync("Approve", "PayrollPeriod", "9", userName: "acc@x");
        await audit.LogAsync("Unlock", "PayrollPeriod", "9", newValues: new { Reason = "السلفة غير صحيحة" }, userName: "admin@x");
    }

    [Fact]
    public async Task Audit_entries_keep_arabic_readable_and_are_searchable()
    {
        using var w = new World();
        await Seed(w);
        var q = w.Scope.ServiceProvider.GetRequiredService<IAuditQueryService>();

        var stored = await w.Db.AuditLogs.SingleAsync(a => a.Action == "Create");
        Assert.Contains("موظف خمسة", stored.NewValues);                  // stored as real Arabic, not م...
        Assert.DoesNotContain("\\u", stored.NewValues);

        var found = await q.GetPagedAsync(new AuditQueryDto { Text = "السلفة" });
        Assert.Equal("Unlock", found.Items.Single().Action);
    }

    [Fact]
    public async Task Audit_filters_combine_and_the_newest_entry_comes_first()
    {
        using var w = new World();
        await Seed(w);
        var q = w.Scope.ServiceProvider.GetRequiredService<IAuditQueryService>();

        var all = await q.GetPagedAsync(new AuditQueryDto());
        Assert.Equal(4, all.TotalCount);
        Assert.Equal("Unlock", all.Items[0].Action);                               // newest first
        Assert.Equal("Create", all.Items[^1].Action);

        Assert.Equal(2, (await q.GetPagedAsync(new AuditQueryDto { User = "admin" })).TotalCount);
        Assert.Equal(2, (await q.GetPagedAsync(new AuditQueryDto { Entity = "PayrollPeriod" })).TotalCount);
        Assert.Equal(1, (await q.GetPagedAsync(new AuditQueryDto { Action = "Approve" })).TotalCount);
        Assert.Equal(1, (await q.GetPagedAsync(new AuditQueryDto { User = "admin", Entity = "PayrollPeriod" })).TotalCount);
        Assert.Equal(2, (await q.GetPagedAsync(new AuditQueryDto { Text = "5" })).TotalCount);      // entity id 5 (matches by id and by value)
        Assert.Equal(new[] { "Approve", "Create", "Unlock", "Update" }, (await q.GetActionsAsync()).ToArray());
        Assert.Equal(new[] { "Employee", "PayrollPeriod" }, (await q.GetEntitiesAsync()).ToArray());
    }

    [Fact]
    public async Task Audit_date_filters_use_whole_local_days_and_paging_works()
    {
        using var w = new World();
        await Seed(w);
        var q = w.Scope.ServiceProvider.GetRequiredService<IAuditQueryService>();
        var today = DateTime.Now.Date;

        Assert.Equal(4, (await q.GetPagedAsync(new AuditQueryDto { FromLocalDate = today, ToLocalDate = today })).TotalCount);   // "to" includes the whole day
        Assert.Equal(0, (await q.GetPagedAsync(new AuditQueryDto { FromLocalDate = today.AddDays(1) })).TotalCount);
        Assert.Equal(0, (await q.GetPagedAsync(new AuditQueryDto { ToLocalDate = today.AddDays(-1) })).TotalCount);

        var page2 = await q.GetPagedAsync(new AuditQueryDto { PageSize = 3, Page = 2 });
        Assert.Single(page2.Items);
        Assert.Equal(2, page2.TotalPages);
    }

    [Fact]
    public async Task Audit_rows_show_pretty_json_and_survive_values_that_are_not_json()
    {
        using var w = new World();
        await Seed(w);
        w.Db.AuditLogs.Add(new AuditLog { Timestamp = DateTime.UtcNow, Action = "Odd", EntityName = "X", NewValues = "plain text, not json" });
        await w.Db.SaveChangesAsync();
        var q = w.Scope.ServiceProvider.GetRequiredService<IAuditQueryService>();

        var update = (await q.GetPagedAsync(new AuditQueryDto { Action = "Update" })).Items.Single();
        Assert.Contains("\n", update.NewValues);                       // indented, multi-line
        Assert.Contains("\"InsuredSalary\": 200", update.NewValues);
        Assert.Equal("plain text, not json", (await q.GetPagedAsync(new AuditQueryDto { Action = "Odd" })).Items.Single().NewValues);
        Assert.Null((await q.GetPagedAsync(new AuditQueryDto { Action = "Approve" })).Items.Single().NewValues);
    }
}
