using HrPayroll.BLL.Services;
using HrPayroll.DAL.Data;
using HrPayroll.DAL.Entities;
using HrPayroll.DAL.Enums;
using HrPayroll.DAL.Repositories;
using HrPayroll.DAL.Seed;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace HrPayroll.Tests;

/// <summary>Self-service rules: an employee sees their own approved payslips and nothing else.</summary>
public class PayslipServiceTests
{
    private record Env(AppDbContext Db, UnitOfWork Uow, PayrollService Payroll, PayslipService Svc, int PeriodId,
                       Employee A, Employee B, Dictionary<string, int> Comp);

    // Employee A (user "uA") and B (user "uB"), both calculated for November 2026. A has a loan, B has a commission.
    private static async Task<Env> CreateAsync()
    {
        var db = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        await DbSeeder.SeedBranchesAsync(db);
        await DbSeeder.SeedComponentsAsync(db);
        var uow = new UnitOfWork(db);
        var audit = new TestAudit();
        var comp = await db.PayComponents.ToDictionaryAsync(c => c.Code, c => c.Id);
        var branch = await db.Branches.OrderBy(b => b.Id).FirstAsync();

        Employee Make(string code, string user, decimal insured) => new()
        {
            Code = code, NameAr = "موظف " + code, NameEn = "Employee " + code, BranchId = branch.Id,
            HireDate = new DateTime(2021, 3, 1), InsuredSalary = insured, UserId = user
        };
        var a = Make("A", "uA", 10000);
        var b = Make("B", "uB", 20000);
        db.Employees.AddRange(a, b);
        await db.SaveChangesAsync();

        var period = new PayrollPeriod { Year = 2026, Month = 11 };
        db.PayrollPeriods.Add(period);
        await db.SaveChangesAsync();

        void Fixed(Employee e, string c, decimal amt) => db.EmployeeComponents.Add(new EmployeeComponent { EmployeeId = e.Id, ComponentId = comp[c], Amount = amt, EffectiveFrom = new DateTime(2026, 1, 1) });
        void Monthly(Employee e, string c, decimal amt) => db.MonthlyInputs.Add(new MonthlyInput { PeriodId = period.Id, EmployeeId = e.Id, ComponentId = comp[c], Amount = amt });
        Fixed(a, "basic_salary", 5000); Fixed(a, "phone_allowance", 300); Monthly(a, "loan_ded", 777);
        Fixed(b, "basic_salary", 9000); Monthly(b, "stones_commission", 1234.5m);
        await db.SaveChangesAsync();

        var payroll = new PayrollService(uow, audit, new FakeUser());
        await payroll.CalculateAsync(period.Id);
        return new Env(db, uow, payroll, new PayslipService(uow, new EmployeeService(uow, audit)), period.Id, a, b, comp);
    }

    private static async Task SetStatus(Env e, PeriodStatus s)
    {
        var p = await e.Db.PayrollPeriods.SingleAsync();
        p.Status = s;
        await e.Db.SaveChangesAsync();
    }

    // ---------- who sees what ----------

    [Fact]
    public async Task Nothing_is_visible_until_the_month_is_approved()
    {
        var e = await CreateAsync();   // calculated only
        Assert.Null(await e.Svc.GetMyPayslipAsync("uA", e.PeriodId));
        Assert.Empty((await e.Svc.GetMyOverviewAsync("uA"))!.History);

        await e.Payroll.ApproveAsync(e.PeriodId);
        Assert.NotNull(await e.Svc.GetMyPayslipAsync("uA", e.PeriodId));
        Assert.Single((await e.Svc.GetMyOverviewAsync("uA"))!.History);

        await e.Payroll.UnapproveAsync(e.PeriodId, "recheck");       // taken back
        Assert.Null(await e.Svc.GetMyPayslipAsync("uA", e.PeriodId));
        Assert.Empty((await e.Svc.GetMyOverviewAsync("uA"))!.History);

        await e.Payroll.ApproveAsync(e.PeriodId);
        await e.Payroll.LockAsync(e.PeriodId);                        // locked stays visible
        Assert.NotNull(await e.Svc.GetMyPayslipAsync("uA", e.PeriodId));
    }

    [Fact]
    public async Task An_employee_only_ever_gets_their_own_payslip()
    {
        var e = await CreateAsync();
        await e.Payroll.ApproveAsync(e.PeriodId);

        var a = (await e.Svc.GetMyPayslipAsync("uA", e.PeriodId))!;
        var b = (await e.Svc.GetMyPayslipAsync("uB", e.PeriodId))!;

        // same period id for both, different people: each gets their own numbers
        Assert.Equal("A", a.EmployeeCode);
        Assert.Equal("B", b.EmployeeCode);
        Assert.Equal(5300m, a.Gross);
        Assert.Equal(10234.5m, b.Gross);
        Assert.Contains(a.Deductions, d => d.Amount == 777m);
        Assert.DoesNotContain(b.Deductions, d => d.Amount == 777m);          // B never sees A's loan
        Assert.DoesNotContain(a.Earnings, l => l.Amount == 1234.5m);         // A never sees B's commission
        Assert.NotEqual(a.PayslipId, b.PayslipId);
    }

    [Fact]
    public async Task Unknown_users_and_unknown_months_get_nothing()
    {
        var e = await CreateAsync();
        await e.Payroll.ApproveAsync(e.PeriodId);

        Assert.Null(await e.Svc.GetMyOverviewAsync("nobody"));
        Assert.Null(await e.Svc.GetMyPayslipAsync("nobody", e.PeriodId));
        Assert.Null(await e.Svc.GetMyPayslipAsync("uA", 99999));
        Assert.Null(await e.Svc.GetMyPayslipAsync("", e.PeriodId));
    }

    [Fact]
    public async Task A_user_linked_to_nobody_cannot_borrow_anothers_payslip()
    {
        var e = await CreateAsync();
        await e.Payroll.ApproveAsync(e.PeriodId);
        // unlink A: the account no longer maps to an employee
        (await e.Db.Employees.SingleAsync(x => x.Code == "A")).UserId = null;
        await e.Db.SaveChangesAsync();
        Assert.Null(await e.Svc.GetMyPayslipAsync("uA", e.PeriodId));
        Assert.Null(await e.Svc.GetMyOverviewAsync("uA"));
    }

    // ---------- content ----------

    [Fact]
    public async Task Payslip_splits_earnings_and_deductions_and_totals_match_the_snapshot()
    {
        var e = await CreateAsync();
        await e.Payroll.ApproveAsync(e.PeriodId);
        var a = (await e.Svc.GetMyPayslipAsync("uA", e.PeriodId))!;

        Assert.Equal(new[] { 5000m, 300m }, a.Earnings.Select(l => l.Amount).ToArray());
        Assert.Equal(new[] { 777m, 1100m }, a.Deductions.Select(l => l.Amount).ToArray());   // loan, then insurance 10000 x 11% (configured order)
        Assert.Equal(a.Earnings.Sum(l => l.Amount), a.Gross);
        Assert.Equal(a.Deductions.Sum(l => l.Amount), a.TotalDeductions);
        Assert.Equal(a.Gross - a.TotalDeductions, a.Net);
        Assert.Equal(5300m - 1877m, a.Net);
        Assert.Equal(2026, a.Year);
        Assert.Equal(11, a.Month);
        Assert.Equal(10000m, a.InsuredSalary);
        Assert.Equal(new DateTime(2021, 3, 1), a.HireDate);
        Assert.NotEmpty(a.BranchName);
    }

    [Fact]
    public async Task The_employees_own_view_never_includes_review_warnings_but_hr_view_does()
    {
        var e = await CreateAsync();
        // make A's net negative so a warning exists
        e.Db.MonthlyInputs.Add(new MonthlyInput { PeriodId = e.PeriodId, EmployeeId = e.A.Id, ComponentId = e.Comp["buffet_ded"], Amount = 9000 });
        await e.Db.SaveChangesAsync();
        await e.Payroll.CalculateAsync(e.PeriodId);
        await e.Payroll.ApproveAsync(e.PeriodId);

        var mine = (await e.Svc.GetMyPayslipAsync("uA", e.PeriodId))!;
        Assert.True(mine.Net < 0);
        Assert.Empty(mine.Warnings);

        var hr = (await e.Svc.GetPayslipAsync(mine.PayslipId))!;
        Assert.Contains("NegativeNet", hr.Warnings);
        Assert.Equal(mine.Net, hr.Net);
        Assert.Null(await e.Svc.GetPayslipAsync(99999));
    }

    [Fact]
    public async Task Approved_payslip_is_a_snapshot_and_ignores_later_changes()
    {
        var e = await CreateAsync();
        await e.Payroll.ApproveAsync(e.PeriodId);

        // pay edited afterwards, component renamed afterwards, employee renamed afterwards
        var employees = new EmployeeService(e.Uow, new TestAudit());
        Assert.Contains("Err_PayDateInClosedMonth", (await employees.SaveComponentsAsync(e.A.Id, new DateTime(2026, 11, 25), new() { [e.Comp["basic_salary"]] = 99999 })).Errors);
        await employees.SaveComponentsAsync(e.A.Id, new DateTime(2026, 12, 1), new() { [e.Comp["basic_salary"]] = 99999 });
        (await e.Db.PayComponents.SingleAsync(c => c.Code == "basic_salary")).NameEn = "Renamed later";
        (await e.Db.Employees.SingleAsync(x => x.Code == "A")).NameEn = "Renamed employee";
        await e.Db.SaveChangesAsync();

        var a = (await e.Svc.GetMyPayslipAsync("uA", e.PeriodId))!;
        Assert.Equal(5300m, a.Gross);
        Assert.DoesNotContain(a.Earnings, l => l.Name == "Renamed later");
        Assert.Equal("Employee A", a.EmployeeName.Replace("موظف", "Employee"));   // the name as it was when calculated
    }

    // ---------- the employee page ----------

    [Fact]
    public async Task Overview_shows_profile_current_pay_and_history_newest_first()
    {
        var e = await CreateAsync();
        await e.Payroll.ApproveAsync(e.PeriodId);

        // an older approved month for A
        var oct = new PayrollPeriod { Year = 2026, Month = 10, Status = PeriodStatus.Locked };
        e.Db.PayrollPeriods.Add(oct);
        await e.Db.SaveChangesAsync();
        e.Db.Payslips.Add(new Payslip { PeriodId = oct.Id, EmployeeId = e.A.Id, EmployeeCode = "A", EmployeeNameAr = "x", BranchNameAr = "x", Gross = 100, TotalDeductions = 10, Net = 90 });
        await e.Db.SaveChangesAsync();

        var my = (await e.Svc.GetMyOverviewAsync("uA"))!;

        Assert.Equal("A", my.EmployeeCode);
        Assert.Equal(10000m, my.InsuredSalary);
        Assert.Equal(new[] { 11, 10 }, my.History.Select(h => h.Month).ToArray());
        Assert.Equal(11, my.Latest!.Month);
        // current pay structure: only fixed components that have a value
        Assert.Equal(new[] { "basic_salary", "phone_allowance" }, my.CurrentPay.Select(c => c.Code).ToArray());
        Assert.Equal(5000m, my.CurrentPay.First().Amount);
    }

    [Fact]
    public async Task Another_employees_months_never_appear_in_the_history()
    {
        var e = await CreateAsync();
        await e.Payroll.ApproveAsync(e.PeriodId);
        var sep = new PayrollPeriod { Year = 2026, Month = 9, Status = PeriodStatus.Approved };
        e.Db.PayrollPeriods.Add(sep);
        await e.Db.SaveChangesAsync();
        e.Db.Payslips.Add(new Payslip { PeriodId = sep.Id, EmployeeId = e.B.Id, EmployeeCode = "B", EmployeeNameAr = "x", BranchNameAr = "x", Gross = 1, Net = 1 });   // B only
        await e.Db.SaveChangesAsync();

        Assert.Equal(new[] { 11 }, (await e.Svc.GetMyOverviewAsync("uA"))!.History.Select(h => h.Month).ToArray());
        Assert.Equal(new[] { 11, 9 }, (await e.Svc.GetMyOverviewAsync("uB"))!.History.Select(h => h.Month).ToArray());
        Assert.Null(await e.Svc.GetMyPayslipAsync("uA", sep.Id));   // A has no September payslip even though the month is approved
    }
}
