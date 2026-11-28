using HrPayroll.DAL.Constants;
using HrPayroll.DAL.Data;
using HrPayroll.DAL.Entities;
using HrPayroll.DAL.Enums;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace HrPayroll.DAL.Seed;

/// <summary>
/// Idempotent seeding: running it twice never duplicates rows and never overwrites edits
/// (rows are matched by key and only inserted when missing).
/// </summary>
public static class DbSeeder
{
    public static async Task SeedAsync(IServiceProvider services)
    {
        using var scope = services.CreateScope();
        var sp = scope.ServiceProvider;
        var db = sp.GetRequiredService<AppDbContext>();
        var log = sp.GetRequiredService<ILoggerFactory>().CreateLogger("DbSeeder");

        await SeedBranchesAsync(db);
        await SeedComponentsAsync(db);
        await SeedRolesAndPermissionsAsync(db, sp.GetRequiredService<RoleManager<IdentityRole>>());
        await SeedAdminAsync(sp.GetRequiredService<UserManager<ApplicationUser>>(),
                             sp.GetRequiredService<IConfiguration>(), log);
    }

    // Branch list from the hidden "lists" sheet. English names are suggestions; edit them in the UI.
    public static async Task SeedBranchesAsync(AppDbContext db)
    {
        var branches = new (string Ar, string En)[]
        {
            ("فرع اركان ارم", "Arkan Aram Branch"),
            ("فرع اركان سيران", "Arkan Seran Branch"),
            ("فرع التجمع (90)", "Tagamoa (90) Branch"),
            ("فرع الكوربة", "Korba Branch"),
        };
        var existing = await db.Branches.IgnoreQueryFilters().Select(b => b.NameAr).ToListAsync();
        foreach (var (ar, en) in branches.Where(b => !existing.Contains(b.Ar)))
            db.Branches.Add(new Branch { NameAr = ar, NameEn = en });
        await db.SaveChangesAsync();
    }

    // Pay components, in the same order as the Excel payroll sheet columns.
    // Insured salary is an employee field (not a component) because it is excluded from gross.
    public static async Task SeedComponentsAsync(AppDbContext db)
    {
        var E = ComponentKind.Earning; var D = ComponentKind.Deduction; var CC = ComponentKind.CompanyContribution;
        var F = ComponentSource.Fixed; var M = ComponentSource.Monthly; var C = ComponentSource.Calculated;

        var list = new (string Code, string Ar, string En, ComponentKind K, ComponentSource S, CalcType Ct, decimal Rate)[]
        {
            ("basic_salary",        "الراتب الاساسى",            "Basic salary",            E, F, CalcType.None, 0),
            ("fuel_allowance",      "بدل بنزين",                 "Fuel allowance",          E, F, CalcType.None, 0),
            ("stones_commission",   "عمولة احجار",               "Stones commission",       E, M, CalcType.None, 0),
            ("diamond_commission",  "عمولة الماس",               "Diamond commission",      E, M, CalcType.None, 0),
            ("company_borne_tax",   "تحمل الشركة",               "Company-borne tax",       E, F, CalcType.None, 0),
            ("travel_allowance",    "بدل سفر",                   "Travel allowance",        E, F, CalcType.None, 0),
            ("phone_allowance",     "بدل تليفون",                "Phone allowance",         E, F, CalcType.None, 0),
            ("buffet_ded",          "بوفيه",                     "Buffet",                  D, M, CalcType.None, 0),
            ("takaful_fund",        "صندوق تكافل",               "Takaful fund",            D, F, CalcType.None, 0),
            ("phone_ded",           "خصم تليفونات",              "Phone deduction",         D, M, CalcType.None, 0),
            ("premium_card",        "Premium Card",              "Premium Card",            D, M, CalcType.None, 0),
            ("fellowship_fund",     "صندوق زماله",               "Fellowship fund",         D, F, CalcType.None, 0),
            ("hajj_umrah_fund",     "صندوق حج وعمرة",            "Hajj and Umrah fund",     D, F, CalcType.None, 0),
            ("hours_penalty",       "جزاء عدم استكمال ساعات",    "Incomplete hours penalty",D, M, CalcType.None, 0),
            ("umrah_fund",          "صندوق العمرة",              "Umrah fund",              D, F, CalcType.None, 0),
            ("medical_ins",         "تامين طبى",                 "Medical insurance",       D, F, CalcType.None, 0),
            ("income_tax",          "الضرائب",                   "Income tax",              D, F, CalcType.None, 0),
            ("loan_ded",            "خصم سلفة",                  "Loan deduction",          D, M, CalcType.None, 0),
            ("social_ins_emp",      "التامينات",                 "Social insurance",        D, C, CalcType.PercentOfInsuredSalary, 0.11m),
            ("family_ins",          "اشتراك تأمين عائلي",        "Family insurance",        D, M, CalcType.None, 0),
            // Employer cost: insured salary x rate; not part of gross, deductions or net. The rate is editable on the Pay components page.
            ("social_ins_company",  "حصة الشركة في التأمينات",   "Company social insurance share", CC, C, CalcType.PercentOfInsuredSalary, 0.1875m),
        };

        var existing = await db.PayComponents.IgnoreQueryFilters().Select(c => c.Code).ToListAsync();
        // A component added to an existing database goes after everything already configured.
        var nextOrder = existing.Count == 0 ? 0 : await db.PayComponents.IgnoreQueryFilters().MaxAsync(c => c.DisplayOrder);
        var order = 0;
        foreach (var c in list)
        {
            order++;
            if (existing.Contains(c.Code)) continue;
            db.PayComponents.Add(new PayComponent
            {
                Code = c.Code, NameAr = c.Ar, NameEn = c.En, Kind = c.K, Source = c.S,
                CalcType = c.Ct, Rate = c.Rate, DisplayOrder = existing.Count == 0 ? order : ++nextOrder,
                IncludedInGross = c.K == ComponentKind.Earning,
                IsSystem = true
            });
        }
        await db.SaveChangesAsync();
    }

    private static async Task SeedRolesAndPermissionsAsync(AppDbContext db, RoleManager<IdentityRole> roles)
    {
        foreach (var role in AppRoles.All)
            if (!await roles.RoleExistsAsync(role))
                await roles.CreateAsync(new IdentityRole(role));

        // Defaults are inserted only when a role has no permission rows yet, so edits made in the UI survive restarts.
        foreach (var (role, keys) in Permissions.Defaults)
        {
            if (await db.RolePermissions.AnyAsync(p => p.RoleName == role)) continue;
            foreach (var key in keys)
                db.RolePermissions.Add(new RolePermission { RoleName = role, PermissionKey = key });
        }
        await db.SaveChangesAsync();
    }

    // The FIRST admin comes from configuration (Seed:AdminEmail / Seed:AdminPassword), and only while the system has
    // no administrator at all. With no password configured nothing is created, so no default password ever ships to
    // production. Once an administrator exists the settings are ignored: stale credentials left in a config file can
    // never re-create a privileged account (for example after the original admin was renamed or removed).
    private static async Task SeedAdminAsync(UserManager<ApplicationUser> users, IConfiguration config, ILogger log)
    {
        var email = config["Seed:AdminEmail"];
        var password = config["Seed:AdminPassword"];
        var configured = !string.IsNullOrWhiteSpace(email) && !string.IsNullOrWhiteSpace(password);

        if ((await users.GetUsersInRoleAsync(AppRoles.Admin)).Count > 0)
        {
            if (configured) log.LogWarning("An administrator already exists, so the Seed:Admin* settings were ignored. Remove them from the configuration.");
            return;
        }
        if (!configured)
        {
            log.LogWarning("There is no administrator and Seed:AdminEmail / Seed:AdminPassword are not configured: nobody can sign in.");
            return;
        }
        if (await users.FindByEmailAsync(email!) != null)   // that email belongs to an ordinary user: never silently promote it
        {
            log.LogWarning("There is no administrator, but {Email} already exists as an ordinary user, so no admin was created. Give that user the Admin role (or use another Seed:AdminEmail).", email);
            return;
        }

        var admin = new ApplicationUser
        {
            UserName = email, Email = email, EmailConfirmed = true,
            FullName = "System Administrator", IsActive = true
        };
        var result = await users.CreateAsync(admin, password!);
        if (!result.Succeeded)
        {
            log.LogError("Could not create admin user: {Errors}", string.Join("; ", result.Errors.Select(e => e.Description)));
            return;
        }
        await users.AddToRoleAsync(admin, AppRoles.Admin);
        log.LogInformation("Admin user {Email} created.", email);
    }
}
