using HrPayroll.DAL.Data;
using HrPayroll.DAL.Entities;
using HrPayroll.DAL.Enums;
using HrPayroll.DAL.Repositories;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace HrPayroll.Tests;

public class RepositoryTests
{
    private static (AppDbContext Db, UnitOfWork Uow) Create()
    {
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options;
        var db = new AppDbContext(options);
        return (db, new UnitOfWork(db));
    }

    private static async Task<(Branch A, Branch B)> SeedAsync(UnitOfWork uow)
    {
        var a = new Branch { NameAr = "فرع أ", NameEn = "A" };
        var b = new Branch { NameAr = "فرع ب", NameEn = "B" };
        await uow.Repository<Branch>().AddAsync(a);
        await uow.Repository<Branch>().AddAsync(b);
        await uow.CommitAsync();
        for (var i = 1; i <= 25; i++)
            await uow.Employees.AddAsync(new Employee
            {
                Code = $"E{i:000}", NameAr = $"موظف {i}", NameEn = $"Employee {i}",
                BranchId = i <= 10 ? a.Id : b.Id, HireDate = new DateTime(2020, 1, 1), InsuredSalary = 16700,
                IsActive = i != 25
            });
        await uow.CommitAsync();
        return (a, b);
    }

    [Fact]
    public async Task Paging_returns_requested_page_and_total()
    {
        var (_, uow) = Create();
        await SeedAsync(uow);

        var page = await uow.Employees.GetPagedAsync(null, null, null, page: 2, pageSize: 10);

        Assert.Equal(25, page.TotalCount);
        Assert.Equal(3, page.TotalPages);
        Assert.Equal(10, page.Items.Count);
        Assert.Equal("E011", page.Items[0].Code);
    }

    [Fact]
    public async Task Page_size_zero_returns_every_employee_on_one_page()
    {
        var (_, uow) = Create();
        await SeedAsync(uow);

        var page = await uow.Employees.GetPagedAsync(null, null, null, page: 3, pageSize: 0);   // "All"

        Assert.Equal(25, page.TotalCount);
        Assert.Equal(25, page.Items.Count);
        Assert.Equal(1, page.Page);
        Assert.Equal(1, page.TotalPages);
        Assert.Equal("E001", page.Items[0].Code);
    }

    [Fact]
    public async Task Search_and_branch_and_active_filters_combine()
    {
        var (_, uow) = Create();
        var (a, _) = await SeedAsync(uow);

        Assert.Equal(1, (await uow.Employees.GetPagedAsync("E003", null, null, 1, 50)).TotalCount);
        Assert.Equal(10, (await uow.Employees.GetPagedAsync(null, a.Id, null, 1, 50)).TotalCount);
        Assert.Equal(24, (await uow.Employees.GetPagedAsync(null, null, true, 1, 50)).TotalCount);
        Assert.Equal(1, (await uow.Employees.GetPagedAsync("Employee 7", a.Id, true, 1, 50)).TotalCount);
    }

    [Fact]
    public async Task Soft_delete_hides_row_and_frees_the_code()
    {
        var (db, uow) = Create();
        await SeedAsync(uow);

        var emp = await uow.Employees.GetByCodeAsync("E001");
        Assert.NotNull(emp);
        uow.Employees.Remove(emp!);
        await uow.CommitAsync();

        Assert.Null(await uow.Employees.GetByCodeAsync("E001"));
        Assert.Null(await uow.Employees.GetByIdAsync(emp!.Id));   // Find() would wrongly return it
        Assert.Null(await uow.Repository<Branch>().GetByIdAsync(99999));
        Assert.False(await uow.Employees.CodeExistsAsync("E001"));
        Assert.Equal(1, await db.Employees.IgnoreQueryFilters().CountAsync(e => e.Code == "E001")); // still stored
    }

    [Fact]
    public async Task CodeExists_ignores_the_row_being_edited()
    {
        var (_, uow) = Create();
        await SeedAsync(uow);
        var emp = (await uow.Employees.GetByCodeAsync("E002"))!;

        Assert.True(await uow.Employees.CodeExistsAsync("E002"));
        Assert.False(await uow.Employees.CodeExistsAsync("E002", excludeId: emp.Id));
    }

    [Fact]
    public async Task SaveChanges_stamps_audit_dates()
    {
        var (_, uow) = Create();
        await SeedAsync(uow);
        var emp = (await uow.Employees.GetByCodeAsync("E004"))!;
        Assert.True(emp.CreatedAt > DateTime.UtcNow.AddMinutes(-1));
        Assert.Null(emp.UpdatedAt);

        emp.NameAr = "اسم جديد";
        await uow.CommitAsync();
        Assert.NotNull(emp.UpdatedAt);
    }

    [Fact]
    public async Task Published_payslips_only_include_approved_or_locked_periods()
    {
        var (_, uow) = Create();
        var (a, _) = await SeedAsync(uow);
        var emp = (await uow.Employees.GetByCodeAsync("E001"))!;

        async Task AddPeriodWithSlip(int month, PeriodStatus status)
        {
            var p = new PayrollPeriod { Year = 2026, Month = month, Status = status };
            await uow.Periods.AddAsync(p);
            await uow.CommitAsync();
            await uow.Payslips.AddAsync(new Payslip
            {
                PeriodId = p.Id, EmployeeId = emp.Id, EmployeeCode = emp.Code, EmployeeNameAr = emp.NameAr,
                BranchNameAr = a.NameAr, Gross = 100, TotalDeductions = 40, Net = 60
            });
            await uow.CommitAsync();
        }

        await AddPeriodWithSlip(9, PeriodStatus.Locked);
        await AddPeriodWithSlip(10, PeriodStatus.Approved);
        await AddPeriodWithSlip(11, PeriodStatus.Calculated);   // not yet visible to the employee

        var visible = await uow.Payslips.GetPublishedForEmployeeAsync(emp.Id);

        Assert.Equal(new[] { 10, 9 }, visible.Select(p => p.Period.Month).ToArray()); // newest first
    }

    [Fact]
    public async Task Period_lookup_and_latest()
    {
        var (_, uow) = Create();
        await uow.Periods.AddAsync(new PayrollPeriod { Year = 2026, Month = 10 });
        await uow.Periods.AddAsync(new PayrollPeriod { Year = 2026, Month = 11 });
        await uow.Periods.AddAsync(new PayrollPeriod { Year = 2025, Month = 12 });
        await uow.CommitAsync();

        Assert.Equal(11, (await uow.Periods.GetLatestAsync())!.Month);
        Assert.NotNull(await uow.Periods.GetByYearMonthAsync(2025, 12));
        Assert.Null(await uow.Periods.GetByYearMonthAsync(2024, 1));
    }
}
