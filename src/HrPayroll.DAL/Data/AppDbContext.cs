using System.Linq.Expressions;
using HrPayroll.DAL.Abstractions;
using HrPayroll.DAL.Entities;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;

namespace HrPayroll.DAL.Data;

public class AppDbContext : IdentityDbContext<ApplicationUser>
{
    private readonly ICurrentUser? _currentUser;

    public AppDbContext(DbContextOptions<AppDbContext> options, ICurrentUser? currentUser = null) : base(options)
        => _currentUser = currentUser;

    public DbSet<Branch> Branches => Set<Branch>();
    public DbSet<Employee> Employees => Set<Employee>();
    public DbSet<PayComponent> PayComponents => Set<PayComponent>();
    public DbSet<EmployeeComponent> EmployeeComponents => Set<EmployeeComponent>();
    public DbSet<PayrollPeriod> PayrollPeriods => Set<PayrollPeriod>();
    public DbSet<MonthlyInput> MonthlyInputs => Set<MonthlyInput>();
    public DbSet<Payslip> Payslips => Set<Payslip>();
    public DbSet<PayslipLine> PayslipLines => Set<PayslipLine>();
    public DbSet<EmployeeCompanyShare> EmployeeCompanyShares => Set<EmployeeCompanyShare>();
    public DbSet<RolePermission> RolePermissions => Set<RolePermission>();
    public DbSet<AuditLog> AuditLogs => Set<AuditLog>();

    protected override void OnModelCreating(ModelBuilder builder)
    {
        base.OnModelCreating(builder);
        builder.ApplyConfigurationsFromAssembly(typeof(AppDbContext).Assembly);

        // Soft-delete filter + concurrency token for every BaseEntity
        foreach (var et in builder.Model.GetEntityTypes()
                     .Where(t => typeof(BaseEntity).IsAssignableFrom(t.ClrType)))
        {
            builder.Entity(et.ClrType).Property(nameof(BaseEntity.RowVersion)).IsRowVersion();
            var p = Expression.Parameter(et.ClrType, "e");
            var body = Expression.Equal(Expression.Property(p, nameof(BaseEntity.IsDeleted)), Expression.Constant(false));
            builder.Entity(et.ClrType).HasQueryFilter(Expression.Lambda(body, p));
        }

        // Money: decimal(18,2) unless a configuration set its own precision (e.g. PayComponent.Rate)
        foreach (var prop in builder.Model.GetEntityTypes().SelectMany(t => t.GetProperties())
                     .Where(p => (p.ClrType == typeof(decimal) || p.ClrType == typeof(decimal?)) && p.GetPrecision() == null))
        {
            prop.SetPrecision(18);
            prop.SetScale(2);
        }
    }

    public override Task<int> SaveChangesAsync(CancellationToken ct = default)
    {
        var now = DateTime.UtcNow;
        foreach (var e in ChangeTracker.Entries<BaseEntity>())
        {
            if (e.State == EntityState.Added) { e.Entity.CreatedAt = now; e.Entity.CreatedBy ??= _currentUser?.UserName; }
            else if (e.State == EntityState.Modified) { e.Entity.UpdatedAt = now; e.Entity.UpdatedBy = _currentUser?.UserName; }
        }
        return base.SaveChangesAsync(ct);
    }
}
