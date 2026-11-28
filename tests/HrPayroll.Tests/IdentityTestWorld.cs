using HrPayroll.BLL.Services;
using HrPayroll.BLL.Services.Interfaces;
using HrPayroll.DAL.Data;
using HrPayroll.DAL.Entities;
using HrPayroll.DAL.Repositories;
using HrPayroll.DAL.Repositories.Interfaces;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace HrPayroll.Tests;

/// <summary>
/// A real Identity stack (UserManager, SignInManager, lockout and password rules as in production) and the application
/// services on an in-memory database, for tests of the account, user and seeding rules.
/// </summary>
internal sealed class IdentityTestWorld : IDisposable
{
    public ServiceProvider Provider { get; }
    public IServiceScope Scope { get; }
    public DefaultHttpContext HttpContext { get; }

    public AppDbContext Db => Scope.ServiceProvider.GetRequiredService<AppDbContext>();
    public UserManager<ApplicationUser> Users => Scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
    public RoleManager<IdentityRole> Roles => Scope.ServiceProvider.GetRequiredService<RoleManager<IdentityRole>>();
    public IUnitOfWork Uow => Scope.ServiceProvider.GetRequiredService<IUnitOfWork>();
    public T Get<T>() where T : notnull => Scope.ServiceProvider.GetRequiredService<T>();

    public IdentityTestWorld(Dictionary<string, string?>? config = null)
    {
        var name = Guid.NewGuid().ToString();
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton<IConfiguration>(new ConfigurationBuilder().AddInMemoryCollection(config ?? new()).Build());
        services.AddDbContext<AppDbContext>(o => o.UseInMemoryDatabase(name));

        // same rules as DalServiceCollectionExtensions
        services.AddIdentity<ApplicationUser, IdentityRole>(o =>
            {
                o.Password.RequiredLength = 8;
                o.Lockout.MaxFailedAccessAttempts = 5;
                o.Lockout.DefaultLockoutTimeSpan = TimeSpan.FromMinutes(10);
                o.User.RequireUniqueEmail = true;
            })
            .AddEntityFrameworkStores<AppDbContext>().AddDefaultTokenProviders();

        // A plain holder instead of the real accessor: that one keeps the context in an AsyncLocal, which is lost when the
        // async setup method returns, so the test body would see a null HttpContext.
        var accessor = new FixedHttpContextAccessor();
        services.AddSingleton<IHttpContextAccessor>(accessor);
        services.AddScoped<IUnitOfWork, UnitOfWork>();
        services.AddScoped<IAuditService, AuditService>();
        services.AddScoped<IUserService, UserService>();
        services.AddScoped<IEmployeeService, EmployeeService>();
        services.AddScoped<IBranchService, BranchService>();
        services.AddScoped<ICompanyShareService, CompanyShareService>();
        services.AddScoped<IAccountService, AccountService>();

        Provider = services.BuildServiceProvider();
        Scope = Provider.CreateScope();

        // SignInManager writes the sign-in cookie to the current response
        HttpContext = new DefaultHttpContext { RequestServices = Scope.ServiceProvider };
        accessor.HttpContext = HttpContext;
    }

    public void Dispose() { Scope.Dispose(); Provider.Dispose(); }

    public async Task<int> BranchAsync(string nameAr = "فرع", bool active = true)
    {
        var existing = await Db.Branches.FirstOrDefaultAsync(b => b.NameAr == nameAr);
        if (existing != null) return existing.Id;
        var b = new Branch { NameAr = nameAr, NameEn = nameAr, IsActive = active };
        Db.Branches.Add(b);
        await Db.SaveChangesAsync();
        return b.Id;
    }

    public async Task<Employee> EmployeeAsync(string code, bool active = true, string? userId = null, int? branchId = null)
    {
        var e = new Employee
        {
            Code = code, NameAr = "موظف " + code, NameEn = "Employee " + code, BranchId = branchId ?? await BranchAsync(),
            HireDate = new DateTime(2020, 1, 1), IsActive = active, UserId = userId
        };
        Db.Employees.Add(e);
        await Db.SaveChangesAsync();
        return e;
    }

    public async Task<ApplicationUser> UserAsync(string email, string role, string password = "Passw0rd!x", bool active = true)
    {
        if (!await Roles.RoleExistsAsync(role)) await Roles.CreateAsync(new IdentityRole(role));
        var u = new ApplicationUser { UserName = email, Email = email, FullName = email, IsActive = active, EmailConfirmed = true };
        var created = await Users.CreateAsync(u, password);
        if (!created.Succeeded) throw new InvalidOperationException(string.Join(", ", created.Errors.Select(e => e.Description)));
        await Users.AddToRoleAsync(u, role);
        return u;
    }
}

internal sealed class FixedHttpContextAccessor : IHttpContextAccessor
{
    public HttpContext? HttpContext { get; set; }
}
