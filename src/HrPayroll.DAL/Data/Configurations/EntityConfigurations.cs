using HrPayroll.DAL.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace HrPayroll.DAL.Data.Configurations;

// Unique indexes are filtered on IsDeleted = 0 so a soft-deleted row never blocks re-use of a key.
// All foreign keys use Restrict (no cascades) except PayslipLine, which belongs to its Payslip.

public class BranchConfig : IEntityTypeConfiguration<Branch>
{
    public void Configure(EntityTypeBuilder<Branch> b)
    {
        b.Property(x => x.NameAr).IsRequired().HasMaxLength(150);
        b.Property(x => x.NameEn).HasMaxLength(150);
        b.HasIndex(x => x.NameAr).IsUnique().HasFilter("[IsDeleted] = 0");
    }
}

public class EmployeeConfig : IEntityTypeConfiguration<Employee>
{
    public void Configure(EntityTypeBuilder<Employee> b)
    {
        b.Property(x => x.Code).IsRequired().HasMaxLength(20);
        b.Property(x => x.NameAr).IsRequired().HasMaxLength(200);
        b.Property(x => x.NameEn).HasMaxLength(200);
        b.Property(x => x.HireDate).HasColumnType("date");
        b.Property(x => x.UserId).HasMaxLength(450);
        b.Property(x => x.AccountNumber).HasMaxLength(50);   // an IBAN (max 34 characters) plus the spaces people type between groups
        b.HasIndex(x => x.Code).IsUnique().HasFilter("[IsDeleted] = 0");
        b.HasIndex(x => x.UserId).IsUnique().HasFilter("[UserId] IS NOT NULL AND [IsDeleted] = 0");
        // Backstop for the service check (which also ignores spaces, dashes and case): one employee per account number.
        b.HasIndex(x => x.AccountNumber).IsUnique().HasFilter("[AccountNumber] IS NOT NULL AND [IsDeleted] = 0");
        b.HasIndex(x => x.BranchId);
        b.HasOne(x => x.Branch).WithMany(x => x.Employees).HasForeignKey(x => x.BranchId).OnDelete(DeleteBehavior.Restrict);
    }
}

public class PayComponentConfig : IEntityTypeConfiguration<PayComponent>
{
    public void Configure(EntityTypeBuilder<PayComponent> b)
    {
        b.Property(x => x.Code).IsRequired().HasMaxLength(50);
        b.Property(x => x.NameAr).IsRequired().HasMaxLength(150);
        b.Property(x => x.NameEn).IsRequired().HasMaxLength(150);
        b.Property(x => x.Rate).HasPrecision(9, 4);
        b.HasIndex(x => x.Code).IsUnique().HasFilter("[IsDeleted] = 0");
    }
}

public class EmployeeComponentConfig : IEntityTypeConfiguration<EmployeeComponent>
{
    public void Configure(EntityTypeBuilder<EmployeeComponent> b)
    {
        b.Property(x => x.EffectiveFrom).HasColumnType("date");
        b.Property(x => x.EffectiveTo).HasColumnType("date");
        b.HasIndex(x => new { x.EmployeeId, x.ComponentId, x.EffectiveFrom }).IsUnique().HasFilter("[IsDeleted] = 0");
        b.HasOne(x => x.Employee).WithMany(x => x.Components).HasForeignKey(x => x.EmployeeId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne(x => x.Component).WithMany().HasForeignKey(x => x.ComponentId).OnDelete(DeleteBehavior.Restrict);
    }
}

public class PayrollPeriodConfig : IEntityTypeConfiguration<PayrollPeriod>
{
    public void Configure(EntityTypeBuilder<PayrollPeriod> b)
    {
        b.Property(x => x.ApprovedBy).HasMaxLength(256);
        b.Property(x => x.LockedBy).HasMaxLength(256);
        b.HasIndex(x => new { x.Year, x.Month }).IsUnique().HasFilter("[IsDeleted] = 0");
        b.ToTable(t => t.HasCheckConstraint("CK_PayrollPeriod_Month", "[Month] BETWEEN 1 AND 12"));
    }
}

public class MonthlyInputConfig : IEntityTypeConfiguration<MonthlyInput>
{
    public void Configure(EntityTypeBuilder<MonthlyInput> b)
    {
        b.HasIndex(x => new { x.PeriodId, x.EmployeeId, x.ComponentId }).IsUnique().HasFilter("[IsDeleted] = 0");
        b.HasOne(x => x.Period).WithMany().HasForeignKey(x => x.PeriodId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne(x => x.Employee).WithMany().HasForeignKey(x => x.EmployeeId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne(x => x.Component).WithMany().HasForeignKey(x => x.ComponentId).OnDelete(DeleteBehavior.Restrict);
    }
}

public class PayslipConfig : IEntityTypeConfiguration<Payslip>
{
    public void Configure(EntityTypeBuilder<Payslip> b)
    {
        b.Property(x => x.EmployeeCode).IsRequired().HasMaxLength(20);
        b.Property(x => x.EmployeeNameAr).IsRequired().HasMaxLength(200);
        b.Property(x => x.EmployeeNameEn).HasMaxLength(200);
        b.Property(x => x.BranchNameAr).IsRequired().HasMaxLength(150);
        b.Property(x => x.BranchNameEn).HasMaxLength(150);
        b.Property(x => x.Warnings).HasMaxLength(1000);
        b.HasIndex(x => new { x.PeriodId, x.EmployeeId }).IsUnique().HasFilter("[IsDeleted] = 0");
        b.HasIndex(x => x.EmployeeId);
        b.HasOne(x => x.Period).WithMany().HasForeignKey(x => x.PeriodId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne(x => x.Employee).WithMany().HasForeignKey(x => x.EmployeeId).OnDelete(DeleteBehavior.Restrict);
    }
}

public class PayslipLineConfig : IEntityTypeConfiguration<PayslipLine>
{
    public void Configure(EntityTypeBuilder<PayslipLine> b)
    {
        b.Property(x => x.ComponentCode).IsRequired().HasMaxLength(50);
        b.Property(x => x.NameAr).IsRequired().HasMaxLength(150);
        b.Property(x => x.NameEn).IsRequired().HasMaxLength(150);
        b.HasIndex(x => x.PayslipId);
        b.HasOne(x => x.Payslip).WithMany(x => x.Lines).HasForeignKey(x => x.PayslipId).OnDelete(DeleteBehavior.Cascade);
    }
}

public class EmployeeCompanyShareConfig : IEntityTypeConfiguration<EmployeeCompanyShare>
{
    public void Configure(EntityTypeBuilder<EmployeeCompanyShare> b)
    {
        b.Property(x => x.EffectiveFrom).HasColumnType("date");
        b.HasIndex(x => new { x.EmployeeId, x.EffectiveFrom }).IsUnique().HasFilter("[IsDeleted] = 0");
        b.HasOne(x => x.Employee).WithMany().HasForeignKey(x => x.EmployeeId).OnDelete(DeleteBehavior.Restrict);
    }
}

public class RolePermissionConfig : IEntityTypeConfiguration<RolePermission>
{
    public void Configure(EntityTypeBuilder<RolePermission> b)
    {
        b.Property(x => x.RoleName).IsRequired().HasMaxLength(256);
        b.Property(x => x.PermissionKey).IsRequired().HasMaxLength(100);
        b.HasIndex(x => new { x.RoleName, x.PermissionKey }).IsUnique();
    }
}

public class AuditLogConfig : IEntityTypeConfiguration<AuditLog>
{
    public void Configure(EntityTypeBuilder<AuditLog> b)
    {
        b.Property(x => x.UserId).HasMaxLength(450);
        b.Property(x => x.UserName).HasMaxLength(256);
        b.Property(x => x.Action).IsRequired().HasMaxLength(50);
        b.Property(x => x.EntityName).IsRequired().HasMaxLength(100);
        b.Property(x => x.EntityId).HasMaxLength(50);
        b.HasIndex(x => x.Timestamp);
        b.HasIndex(x => new { x.EntityName, x.EntityId });
    }
}
