using ClosedXML.Excel;
using HrPayroll.BLL.Dtos;
using HrPayroll.BLL.Services;
using HrPayroll.DAL.Abstractions;
using HrPayroll.DAL.Data;
using HrPayroll.DAL.Entities;
using HrPayroll.DAL.Enums;
using HrPayroll.DAL.Repositories;
using HrPayroll.DAL.Seed;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace HrPayroll.Tests;

internal class FakeUser : ICurrentUser
{
    public string? UserId { get; set; } = "u1";
    public string? UserName { get; set; } = "accountant@test";
}

public class PayrollServiceTests
{
    private record Env(AppDbContext Db, UnitOfWork Uow, PayrollService Svc, TestAudit Audit, FakeUser User,
                       int PeriodId, int BranchId, Dictionary<string, int> Comp);

    private static async Task<Env> CreateAsync(int year = 2026, int month = 11)
    {
        var db = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        await DbSeeder.SeedBranchesAsync(db);
        await DbSeeder.SeedComponentsAsync(db);
        var uow = new UnitOfWork(db);
        var audit = new TestAudit();
        var user = new FakeUser();
        var period = new PayrollPeriod { Year = year, Month = month, Status = PeriodStatus.Open };
        db.PayrollPeriods.Add(period);
        await db.SaveChangesAsync();
        return new Env(db, uow, new PayrollService(uow, audit, user), audit, user, period.Id,
            (await db.Branches.OrderBy(b => b.Id).FirstAsync()).Id,
            await db.PayComponents.ToDictionaryAsync(c => c.Code, c => c.Id));
    }

    /// <summary>Adds an employee with fixed pay values effective 2026-01-01 and optional monthly inputs for the period.</summary>
    private static async Task<Employee> AddEmployee(Env e, string code, decimal insured, Dictionary<string, decimal>? fixedPay = null,
        Dictionary<string, decimal>? monthly = null, DateTime? hired = null, bool active = true, DateTime? fixedFrom = null)
    {
        var emp = new Employee
        {
            Code = code, NameAr = "موظف " + code, NameEn = "Employee " + code, BranchId = e.BranchId,
            HireDate = hired ?? new DateTime(2020, 1, 1), InsuredSalary = insured, IsActive = active
        };
        e.Db.Employees.Add(emp);
        await e.Db.SaveChangesAsync();
        foreach (var (c, amount) in fixedPay ?? new())
            e.Db.EmployeeComponents.Add(new EmployeeComponent { EmployeeId = emp.Id, ComponentId = e.Comp[c], Amount = amount, EffectiveFrom = fixedFrom ?? new DateTime(2026, 1, 1) });
        foreach (var (c, amount) in monthly ?? new())
            e.Db.MonthlyInputs.Add(new MonthlyInput { PeriodId = e.PeriodId, EmployeeId = emp.Id, ComponentId = e.Comp[c], Amount = amount });
        await e.Db.SaveChangesAsync();
        return emp;
    }

    private static async Task SetStatus(Env e, PeriodStatus status)
    {
        var p = await e.Db.PayrollPeriods.SingleAsync();
        p.Status = status;
        await e.Db.SaveChangesAsync();
    }

    private static Dictionary<string, decimal> Fx(decimal basic = 2000, decimal borne = 2291.66m, decimal tax = 2291.66m) =>
        new() { ["basic_salary"] = basic, ["company_borne_tax"] = borne, ["income_tax"] = tax };

    // ---------- calculation ----------

    [Fact]
    public async Task Calculate_writes_a_payslip_per_employee_with_snapshot_lines()
    {
        var e = await CreateAsync();
        await AddEmployee(e, "A1", 16700, Fx(), new() { ["buffet_ded"] = 24, ["loan_ded"] = 2000 });
        await AddEmployee(e, "A2", 16700, new() { ["basic_salary"] = 30000 }, new() { ["stones_commission"] = 1500 });

        var result = await e.Svc.CalculateAsync(e.PeriodId);

        Assert.True(result.Succeeded);
        Assert.Equal(2, result.Value!.EmployeesCalculated);
        var period = await e.Db.PayrollPeriods.SingleAsync();
        Assert.Equal(PeriodStatus.Calculated, period.Status);
        Assert.NotNull(period.CalculatedAt);

        var a1 = await e.Db.Payslips.Include(p => p.Lines).SingleAsync(p => p.EmployeeCode == "A1");
        Assert.Equal(4291.66m, a1.Gross);
        Assert.Equal(6152.66m, a1.TotalDeductions);
        Assert.Equal(-1861.00m, a1.Net);
        Assert.Equal("NegativeNet", a1.Warnings);
        Assert.Equal("موظف A1", a1.EmployeeNameAr);
        Assert.NotEmpty(a1.BranchNameAr);
        Assert.Equal(16700m, a1.InsuredSalary);
        Assert.Equal(new[] { "basic_salary", "company_borne_tax", "buffet_ded", "income_tax", "loan_ded", "social_ins_emp", "social_ins_company" },
                     a1.Lines.OrderBy(l => l.DisplayOrder).Select(l => l.ComponentCode).ToArray());
        // The company share is stored with the payslip (16700 x 18.75%) but is not in gross, deductions or net (checked above)
        Assert.Equal(3131.25m, a1.Lines.Single(l => l.ComponentCode == "social_ins_company").Amount);

        var a2 = await e.Db.Payslips.SingleAsync(p => p.EmployeeCode == "A2");
        Assert.Equal(31500m, a2.Gross);
        Assert.Equal(1837m, a2.TotalDeductions);
        Assert.Equal(29663m, a2.Net);
        Assert.Null(a2.Warnings);   // positive net, has monthly input, no tax mismatch
    }

    [Fact]
    public async Task The_value_in_effect_at_the_end_of_the_month_is_used_with_no_proration()
    {
        var e = await CreateAsync();   // November 2026
        var emp = await AddEmployee(e, "A1", 0, new() { ["basic_salary"] = 1000 });
        // raise effective mid-month and another one next month
        var svc = new EmployeeService(e.Uow, e.Audit);
        await svc.SaveComponentsAsync(emp.Id, new DateTime(2026, 11, 15), new() { [e.Comp["basic_salary"]] = 1500 });
        await svc.SaveComponentsAsync(emp.Id, new DateTime(2026, 12, 1), new() { [e.Comp["basic_salary"]] = 9000 });

        await e.Svc.CalculateAsync(e.PeriodId);

        Assert.Equal(1500m, (await e.Db.Payslips.SingleAsync()).Gross);   // November sees the November raise, not the December one
    }

    [Fact]
    public async Task Employees_hired_after_the_month_or_inactive_get_no_payslip()
    {
        var e = await CreateAsync();   // November 2026
        await AddEmployee(e, "OLD", 0, Fx());
        await AddEmployee(e, "LAST", 0, Fx(), hired: new DateTime(2026, 11, 30));     // last day: included
        await AddEmployee(e, "LATE", 0, Fx(), hired: new DateTime(2026, 12, 1));      // next month: left out
        await AddEmployee(e, "OFF", 0, Fx(), active: false);

        var result = await e.Svc.CalculateAsync(e.PeriodId);

        Assert.Equal(new[] { "LAST", "OLD" }, (await e.Db.Payslips.Select(p => p.EmployeeCode).ToListAsync()).OrderBy(x => x).ToArray());
        Assert.Equal(1, result.Value!.NotYetHired);
    }

    [Fact]
    public async Task Recalculating_updates_payslips_in_place_adds_new_and_removes_those_that_no_longer_apply()
    {
        var e = await CreateAsync();
        var a1 = await AddEmployee(e, "A1", 0, new() { ["basic_salary"] = 1000 });
        var a2 = await AddEmployee(e, "A2", 0, new() { ["basic_salary"] = 2000 });
        await e.Svc.CalculateAsync(e.PeriodId);
        var idBefore = (await e.Db.Payslips.SingleAsync(p => p.EmployeeCode == "A1")).Id;

        // A1 gets a monthly value, A2 is deactivated, A3 joins
        e.Db.MonthlyInputs.Add(new MonthlyInput { PeriodId = e.PeriodId, EmployeeId = a1.Id, ComponentId = e.Comp["stones_commission"], Amount = 300 });
        (await e.Db.Employees.FindAsync(a2.Id))!.IsActive = false;
        await e.Db.SaveChangesAsync();
        await AddEmployee(e, "A3", 0, new() { ["basic_salary"] = 500 });

        await e.Svc.CalculateAsync(e.PeriodId);

        var slips = await e.Db.Payslips.Include(p => p.Lines).OrderBy(p => p.EmployeeCode).ToListAsync();
        Assert.Equal(new[] { "A1", "A3" }, slips.Select(p => p.EmployeeCode).ToArray());
        Assert.Equal(idBefore, slips[0].Id);                                   // same payslip row, so links to it stay valid
        Assert.Equal(1300m, slips[0].Gross);
        Assert.Equal(2, slips[0].Lines.Count(l => l.Kind == ComponentKind.Earning));   // no duplicated lines after recalculation
        Assert.Equal(slips.Sum(p => p.Lines.Count), await e.Db.PayslipLines.CountAsync());   // and no orphan lines left behind
    }

    [Fact]
    public async Task Nothing_to_calculate_is_an_error()
    {
        var e = await CreateAsync();
        var result = await e.Svc.CalculateAsync(e.PeriodId);
        Assert.Contains("Err_NoEmployees", result.Errors);
        Assert.Equal(PeriodStatus.Open, (await e.Db.PayrollPeriods.SingleAsync()).Status);
    }

    [Theory]
    [InlineData(PeriodStatus.Approved)]
    [InlineData(PeriodStatus.Locked)]
    public async Task Approved_and_locked_months_cannot_be_recalculated(PeriodStatus status)
    {
        var e = await CreateAsync();
        await AddEmployee(e, "A1", 0, Fx());
        await e.Svc.CalculateAsync(e.PeriodId);
        await SetStatus(e, status);

        Assert.Contains("Err_InvalidTransition", (await e.Svc.CalculateAsync(e.PeriodId)).Errors);
    }

    // ---------- workflow ----------

    [Fact]
    public async Task Full_workflow_open_calculated_approved_locked_and_back()
    {
        var e = await CreateAsync();
        await AddEmployee(e, "A1", 0, Fx(), new() { ["buffet_ded"] = 10 });
        var auditBefore = e.Audit.Calls;

        Assert.Contains("Err_InvalidTransition", (await e.Svc.ApproveAsync(e.PeriodId)).Errors);   // not calculated yet
        Assert.Contains("Err_InvalidTransition", (await e.Svc.LockAsync(e.PeriodId)).Errors);

        await e.Svc.CalculateAsync(e.PeriodId);
        Assert.True((await e.Svc.ApproveAsync(e.PeriodId)).Succeeded);
        var p = await e.Db.PayrollPeriods.SingleAsync();
        Assert.Equal(PeriodStatus.Approved, p.Status);
        Assert.Equal("accountant@test", p.ApprovedBy);
        Assert.NotNull(p.ApprovedAt);

        Assert.True((await e.Svc.LockAsync(e.PeriodId)).Succeeded);
        p = await e.Db.PayrollPeriods.SingleAsync();
        Assert.Equal(PeriodStatus.Locked, p.Status);
        Assert.Equal("accountant@test", p.LockedBy);

        // unlocking needs a reason
        Assert.Contains("Err_ReasonRequired", (await e.Svc.UnlockAsync(e.PeriodId, "  ")).Errors);
        Assert.Equal(PeriodStatus.Locked, (await e.Db.PayrollPeriods.SingleAsync()).Status);
        Assert.True((await e.Svc.UnlockAsync(e.PeriodId, "Wrong loan amount for A1")).Succeeded);
        p = await e.Db.PayrollPeriods.SingleAsync();
        Assert.Equal(PeriodStatus.Approved, p.Status);
        Assert.Null(p.LockedBy);

        Assert.Contains("Err_ReasonRequired", (await e.Svc.UnapproveAsync(e.PeriodId, "")).Errors);
        Assert.True((await e.Svc.UnapproveAsync(e.PeriodId, "Recheck")).Succeeded);
        p = await e.Db.PayrollPeriods.SingleAsync();
        Assert.Equal(PeriodStatus.Calculated, p.Status);
        Assert.Null(p.ApprovedBy);

        // calculate, approve, lock, unlock, unapprove: each one is audited
        Assert.True(e.Audit.Calls - auditBefore >= 5);
    }

    [Fact]
    public async Task Invalid_transitions_are_rejected()
    {
        var e = await CreateAsync();
        await AddEmployee(e, "A1", 0, Fx(), new() { ["buffet_ded"] = 10 });
        Assert.Contains("Err_InvalidTransition", (await e.Svc.UnlockAsync(e.PeriodId, "x")).Errors);      // not locked
        Assert.Contains("Err_InvalidTransition", (await e.Svc.UnapproveAsync(e.PeriodId, "x")).Errors);   // not approved
        await e.Svc.CalculateAsync(e.PeriodId);
        Assert.Contains("Err_InvalidTransition", (await e.Svc.LockAsync(e.PeriodId)).Errors);             // calculated, not approved
        Assert.Contains("Err_NotFound", (await e.Svc.ApproveAsync(99999)).Errors);
    }

    [Fact]
    public async Task Approval_is_refused_when_pay_was_edited_after_the_calculation()
    {
        var e = await CreateAsync();
        var emp = await AddEmployee(e, "A1", 0, new() { ["basic_salary"] = 1000 }, new() { ["buffet_ded"] = 10 });
        await e.Svc.CalculateAsync(e.PeriodId);

        // a manager raises the salary after the accountant calculated
        await new EmployeeService(e.Uow, e.Audit).SaveComponentsAsync(emp.Id, new DateTime(2026, 11, 20), new() { [e.Comp["basic_salary"]] = 1200 });

        var sheet = (await e.Svc.GetSheetAsync(e.PeriodId, null, null))!;
        Assert.True(sheet.IsStale);
        Assert.Contains("Err_PayrollStale", (await e.Svc.ApproveAsync(e.PeriodId)).Errors);
        Assert.Equal(PeriodStatus.Calculated, (await e.Db.PayrollPeriods.SingleAsync()).Status);

        await e.Svc.CalculateAsync(e.PeriodId);
        Assert.False((await e.Svc.GetSheetAsync(e.PeriodId, null, null))!.IsStale);
        Assert.True((await e.Svc.ApproveAsync(e.PeriodId)).Succeeded);
    }

    [Fact]
    public async Task A_new_employee_or_a_changed_component_also_makes_the_calculation_stale()
    {
        var e = await CreateAsync();
        await AddEmployee(e, "A1", 0, new() { ["basic_salary"] = 1000 }, new() { ["buffet_ded"] = 10 });
        await e.Svc.CalculateAsync(e.PeriodId);
        Assert.False((await e.Svc.GetSheetAsync(e.PeriodId, null, null))!.IsStale);

        await AddEmployee(e, "A2", 0, new() { ["basic_salary"] = 500 });
        Assert.True((await e.Svc.GetSheetAsync(e.PeriodId, null, null))!.IsStale);

        // the insurance rate edited in the admin screen also changes what a recalculation would give
        await e.Svc.CalculateAsync(e.PeriodId);
        (await e.Db.Employees.SingleAsync(x => x.Code == "A1")).InsuredSalary = 10000;
        await e.Db.SaveChangesAsync();
        Assert.True((await e.Svc.GetSheetAsync(e.PeriodId, null, null))!.IsStale);
    }

    [Fact]
    public async Task Approved_payslips_are_a_frozen_snapshot()
    {
        var e = await CreateAsync();
        var emp = await AddEmployee(e, "A1", 0, new() { ["basic_salary"] = 1000 }, new() { ["buffet_ded"] = 10 });
        await e.Svc.CalculateAsync(e.PeriodId);
        await e.Svc.ApproveAsync(e.PeriodId);

        // later edits to pay, the component rate and the component name must not touch the approved numbers.
        // A pay change dated inside the approved month is refused outright; one dated after it is allowed.
        var employees = new EmployeeService(e.Uow, e.Audit);
        Assert.Contains("Err_PayDateInClosedMonth", (await employees.SaveComponentsAsync(emp.Id, new DateTime(2026, 11, 25), new() { [e.Comp["basic_salary"]] = 5000 })).Errors);
        Assert.True((await employees.SaveComponentsAsync(emp.Id, new DateTime(2026, 12, 1), new() { [e.Comp["basic_salary"]] = 5000 })).Succeeded);
        var basic = await e.Db.PayComponents.SingleAsync(c => c.Code == "basic_salary");
        basic.NameAr = "اسم جديد";
        await e.Db.SaveChangesAsync();

        var sheet = (await e.Svc.GetSheetAsync(e.PeriodId, null, null))!;
        Assert.False(sheet.IsStale);                         // approved months are final: no stale banner
        Assert.Equal(1000m, sheet.Rows.Single().Gross);
        Assert.Equal("الراتب الاساسى", sheet.Columns.First().NameAr);   // the column name as it was when calculated
    }

    // ---------- fixed pay changes vs approved / locked months ----------

    [Theory]
    [InlineData(PeriodStatus.Approved)]
    [InlineData(PeriodStatus.Locked)]
    public async Task A_pay_change_reaching_an_approved_or_locked_month_is_refused_and_saves_nothing(PeriodStatus status)
    {
        var e = await CreateAsync();   // November 2026
        var emp = await AddEmployee(e, "A1", 0, new() { ["basic_salary"] = 1000 });
        await SetStatus(e, status);
        var svc = new EmployeeService(e.Uow, e.Audit);

        foreach (var date in new[] { new DateTime(2026, 11, 30), new DateTime(2026, 11, 1), new DateTime(2026, 6, 1) })
        {
            var result = await svc.SaveComponentsAsync(emp.Id, date, new() { [e.Comp["basic_salary"]] = 1200, [e.Comp["fuel_allowance"]] = 300 });
            Assert.Contains("Err_PayDateInClosedMonth", result.Errors);
        }

        var rows = await e.Db.EmployeeComponents.AsNoTracking().Where(r => r.EmployeeId == emp.Id).ToListAsync();
        Assert.Single(rows);                                   // nothing added, nothing closed
        Assert.Equal(1000m, rows[0].Amount);
        Assert.Null(rows[0].EffectiveTo);
        Assert.Equal(0, e.Audit.Calls);                       // no audit entry for a refused save
    }

    [Fact]
    public async Task A_pay_change_after_the_closed_month_is_allowed_and_reports_its_date_range()
    {
        var e = await CreateAsync();
        var emp = await AddEmployee(e, "A1", 0, new() { ["basic_salary"] = 1000 });
        await SetStatus(e, PeriodStatus.Locked);
        var svc = new EmployeeService(e.Uow, e.Audit);

        await svc.SaveComponentsAsync(emp.Id, new DateTime(2027, 3, 1), new() { [e.Comp["basic_salary"]] = 2000 });     // scheduled raise
        var result = await svc.SaveComponentsAsync(emp.Id, new DateTime(2026, 12, 1), new() { [e.Comp["basic_salary"]] = 1500 });

        Assert.True(result.Succeeded);
        var saved = Assert.Single(result.Value!);
        Assert.Equal(1500m, saved.Amount);
        Assert.Equal(new DateTime(2026, 12, 1), saved.EffectiveFrom);
        Assert.Equal(new DateTime(2027, 2, 28), saved.EffectiveTo);    // up to the scheduled raise, which is kept
        Assert.Equal(2000m, (await e.Db.EmployeeComponents.SingleAsync(r => r.EffectiveFrom == new DateTime(2027, 3, 1))).Amount);
    }

    [Fact]
    public async Task Reposting_unchanged_values_with_a_closed_date_is_not_an_error()
    {
        var e = await CreateAsync();
        var emp = await AddEmployee(e, "A1", 0, new() { ["basic_salary"] = 1000 });
        await SetStatus(e, PeriodStatus.Approved);

        // the employee page posts every component; leaving them as they are must not be blocked
        var result = await new EmployeeService(e.Uow, e.Audit)
            .SaveComponentsAsync(emp.Id, new DateTime(2026, 11, 1), new() { [e.Comp["basic_salary"]] = 1000, [e.Comp["fuel_allowance"]] = 0 });

        Assert.True(result.Succeeded);
        Assert.Empty(result.Value!);
    }

    [Fact]
    public async Task A_calculated_but_not_approved_month_does_not_block_pay_changes()
    {
        var e = await CreateAsync();
        var emp = await AddEmployee(e, "A1", 0, new() { ["basic_salary"] = 1000 });
        await e.Svc.CalculateAsync(e.PeriodId);

        var result = await new EmployeeService(e.Uow, e.Audit).SaveComponentsAsync(emp.Id, new DateTime(2026, 11, 1), new() { [e.Comp["basic_salary"]] = 1200 });

        Assert.True(result.Succeeded);
        Assert.True((await e.Svc.GetSheetAsync(e.PeriodId, null, null))!.IsStale);   // the existing "recalculate" warning covers it
    }

    [Fact]
    public async Task Closed_through_is_the_last_day_of_the_latest_approved_or_locked_month()
    {
        var periods = new[]
        {
            new PayrollPeriod { Year = 2026, Month = 9, Status = PeriodStatus.Locked },
            new PayrollPeriod { Year = 2026, Month = 10, Status = PeriodStatus.Approved },
            new PayrollPeriod { Year = 2026, Month = 11, Status = PeriodStatus.Calculated },
            new PayrollPeriod { Year = 2026, Month = 12, Status = PeriodStatus.Open }
        };
        Assert.Equal(new DateTime(2026, 10, 31), HrPayroll.BLL.Payroll.PayrollRules.ClosedThrough(periods));
        Assert.Null(HrPayroll.BLL.Payroll.PayrollRules.ClosedThrough(periods.Skip(2)));
        await Task.CompletedTask;
    }

    [Fact]
    public async Task The_employee_page_shows_the_current_range_and_the_next_scheduled_value()
    {
        var e = await CreateAsync();
        var emp = await AddEmployee(e, "A1", 0, new() { ["basic_salary"] = 1000 });
        var svc = new EmployeeService(e.Uow, e.Audit);
        await svc.SaveComponentsAsync(emp.Id, new DateTime(2026, 7, 1), new() { [e.Comp["basic_salary"]] = 1500 });
        await svc.SaveComponentsAsync(emp.Id, new DateTime(2027, 1, 1), new() { [e.Comp["basic_salary"]] = 2000 });

        var details = (await svc.GetDetailsAsync(emp.Id, new DateTime(2026, 12, 2)))!;
        var basic = details.Components.Single(c => c.Code == "basic_salary");

        Assert.Equal(1500m, basic.Amount);
        Assert.Equal(new DateTime(2026, 7, 1), basic.EffectiveFrom);
        Assert.Equal(new DateTime(2026, 12, 31), basic.EffectiveTo);
        Assert.Equal(2000m, basic.NextAmount);
        Assert.Equal(new DateTime(2027, 1, 1), basic.NextEffectiveFrom);
        Assert.Equal(new[] { ValueTiming.Scheduled, ValueTiming.Current, ValueTiming.Past },
                     details.History.Select(h => h.Timing).ToArray());   // newest first
    }

    private static MemoryStream ImportFile(string code, decimal basic)
    {
        var ms = new MemoryStream();
        using (var wb = new XLWorkbook())
        {
            var ws = wb.AddWorksheet("s");
            var headers = new[] { "الكود", "اسم الموظف", "الفرع", "تاريخ التعيين", "الراتب التأميني", "الراتب الاساسى" };
            for (var i = 0; i < headers.Length; i++) ws.Cell(1, i + 1).Value = headers[i];
            ws.Cell(2, 1).Value = code; ws.Cell(2, 2).Value = "x"; ws.Cell(2, 3).Value = "فرع الكوربة";
            ws.Cell(2, 4).Value = new DateTime(2020, 1, 1); ws.Cell(2, 5).Value = 0; ws.Cell(2, 6).Value = basic;
            wb.SaveAs(ms);
        }
        ms.Position = 0;
        return ms;
    }

    [Fact]
    public async Task The_excel_import_refuses_rows_that_would_change_an_approved_month()
    {
        var e = await CreateAsync();
        var emp = await AddEmployee(e, "A1", 0, new() { ["basic_salary"] = 1000 });
        await SetStatus(e, PeriodStatus.Approved);
        var import = new EmployeeImportService(e.Uow, e.Audit);

        var refused = await import.ImportAsync(ImportFile("A1", 1200), new ImportOptionsDto { EffectiveFrom = new DateTime(2026, 11, 1), UpdateExisting = true, DryRun = false });
        Assert.Contains(refused.Messages, m => m.IsError && m.Key == "Imp_PayDateInClosedMonth" && m.Arg == "2026-11-30");
        Assert.Equal(1, refused.Skipped);
        Assert.Equal(1000m, (await e.Db.EmployeeComponents.AsNoTracking().SingleAsync(r => r.EmployeeId == emp.Id)).Amount);

        // the same file unchanged is fine, and a later date goes through
        var unchanged = await import.ImportAsync(ImportFile("A1", 1000), new ImportOptionsDto { EffectiveFrom = new DateTime(2026, 11, 1), UpdateExisting = true, DryRun = false });
        Assert.DoesNotContain(unchanged.Messages, m => m.Key == "Imp_PayDateInClosedMonth");
        var later = await import.ImportAsync(ImportFile("A1", 1200), new ImportOptionsDto { EffectiveFrom = new DateTime(2026, 12, 1), UpdateExisting = true, DryRun = false });
        Assert.Equal(0, later.ErrorCount);
        Assert.Equal(1200m, (await e.Db.EmployeeComponents.AsNoTracking().SingleAsync(r => r.EmployeeId == emp.Id && r.EffectiveFrom == new DateTime(2026, 12, 1))).Amount);
    }

    [Fact]
    public async Task Employees_see_payslips_only_after_approval()
    {
        var e = await CreateAsync();
        var emp = await AddEmployee(e, "A1", 0, new() { ["basic_salary"] = 1000 }, new() { ["buffet_ded"] = 10 });
        await e.Svc.CalculateAsync(e.PeriodId);
        Assert.Empty(await e.Uow.Payslips.GetPublishedForEmployeeAsync(emp.Id));

        await e.Svc.ApproveAsync(e.PeriodId);
        Assert.Single(await e.Uow.Payslips.GetPublishedForEmployeeAsync(emp.Id));

        await e.Svc.UnapproveAsync(e.PeriodId, "fix");
        Assert.Empty(await e.Uow.Payslips.GetPublishedForEmployeeAsync(emp.Id));   // taken back from employees while corrected
    }

    // ---------- the sheet ----------

    [Fact]
    public async Task Sheet_columns_are_the_components_used_and_totals_add_up()
    {
        var e = await CreateAsync();
        await AddEmployee(e, "A1", 16700, new() { ["basic_salary"] = 2000 }, new() { ["buffet_ded"] = 24 });
        await AddEmployee(e, "A2", 16700, new() { ["basic_salary"] = 3000, ["fuel_allowance"] = 100 }, new() { ["loan_ded"] = 500 });
        await e.Svc.CalculateAsync(e.PeriodId);

        var sheet = (await e.Svc.GetSheetAsync(e.PeriodId, null, null))!;

        Assert.Equal(new[] { "basic_salary", "fuel_allowance", "buffet_ded", "loan_ded", "social_ins_emp" }, sheet.Columns.Select(c => c.Code).ToArray());
        // The company share columns are only for users allowed to see the company share
        var withCompany = (await e.Svc.GetSheetAsync(e.PeriodId, null, null, includeCompanyContributions: true))!;
        Assert.Equal("social_ins_company", withCompany.Columns.Last().Code);
        Assert.Equal(2 * 3131.25m, withCompany.ColumnTotals["social_ins_company"]);
        Assert.Equal(sheet.TotalNet, withCompany.TotalNet);
        Assert.Equal(5000m, sheet.ColumnTotals["basic_salary"]);
        Assert.Equal(3674m, sheet.ColumnTotals["social_ins_emp"]);                 // 2 x 1837
        Assert.Equal(sheet.Rows.Sum(r => r.Net), sheet.TotalNet);
        Assert.Equal(5100m, sheet.TotalGross);
        Assert.Equal(sheet.TotalGross - sheet.TotalDeductions, sheet.TotalNet);
        Assert.Equal(0, sheet.WarningCount);
    }

    [Fact]
    public async Task Sheet_filters_by_search_and_branch_and_lists_warnings()
    {
        var e = await CreateAsync();
        await AddEmployee(e, "A1", 0, new() { ["basic_salary"] = 100 }, new() { ["loan_ded"] = 500 });   // negative net
        await AddEmployee(e, "B2", 0, new() { ["basic_salary"] = 100 });                                  // no monthly inputs
        await e.Svc.CalculateAsync(e.PeriodId);

        var all = (await e.Svc.GetSheetAsync(e.PeriodId, null, null))!;
        Assert.Equal(2, all.WarningCount);
        Assert.Contains("NegativeNet", all.Rows.Single(r => r.Code == "A1").Warnings);
        Assert.Contains("NoMonthlyInputs", all.Rows.Single(r => r.Code == "B2").Warnings);

        var one = (await e.Svc.GetSheetAsync(e.PeriodId, null, "b2"))!;
        Assert.Equal("B2", one.Rows.Single().Code);
        Assert.Equal(100m, one.TotalNet);

        var otherBranch = (await e.Db.Branches.OrderBy(b => b.Id).Skip(1).FirstAsync()).Id;
        Assert.Empty((await e.Svc.GetSheetAsync(e.PeriodId, otherBranch, null))!.Rows);
    }

    [Fact]
    public async Task Period_list_shows_totals_and_warning_counts()
    {
        var e = await CreateAsync();
        await AddEmployee(e, "A1", 0, new() { ["basic_salary"] = 1000 }, new() { ["buffet_ded"] = 10 });
        await AddEmployee(e, "A2", 0, new() { ["basic_salary"] = 2000 });   // warning: no monthly inputs
        await e.Svc.CalculateAsync(e.PeriodId);

        var list = await e.Svc.GetPeriodsAsync();
        var p = Assert.Single(list);
        Assert.Equal(2, p.PayslipCount);
        Assert.Equal(3000m, p.TotalGross);
        Assert.Equal(10m, p.TotalDeductions);
        Assert.Equal(2990m, p.TotalNet);
        Assert.Equal(1, p.WarningCount);
    }

    [Fact]
    public async Task A_month_with_saved_payslips_but_open_status_is_flagged_stale()
    {
        var e = await CreateAsync();
        await AddEmployee(e, "A1", 0, new() { ["basic_salary"] = 1000 }, new() { ["buffet_ded"] = 10 });
        await e.Svc.CalculateAsync(e.PeriodId);
        await SetStatus(e, PeriodStatus.Open);   // what the monthly grid does when inputs change after a calculation
        Assert.True((await e.Svc.GetSheetAsync(e.PeriodId, null, null))!.IsStale);
    }

    // ---------- Excel export ----------

    [Fact]
    public async Task Excel_export_follows_the_old_layout_with_deductions_as_negatives()
    {
        var e = await CreateAsync();
        await AddEmployee(e, "A1", 16700, new() { ["basic_salary"] = 20000 }, new() { ["buffet_ded"] = 24 });
        await AddEmployee(e, "A2", 16700, new() { ["basic_salary"] = 30000 }, new() { ["buffet_ded"] = 100 });
        await e.Svc.CalculateAsync(e.PeriodId);

        var bytes = (await e.Svc.BuildSheetExcelAsync(e.PeriodId, null))!;
        using var wb = new XLWorkbook(new MemoryStream(bytes));
        var ws = wb.Worksheet(1);
        int Col(string header) => ws.Row(3).CellsUsed().First(c => c.GetString() == header).Address.ColumnNumber;

        Assert.Equal("مسير الرواتب", ws.Name);
        Assert.Equal("شهر المسير", ws.Cell(1, 1).GetString());
        Assert.Equal("A1", ws.Cell(4, Col("الكود")).GetString());
        Assert.Equal(20000.0, ws.Cell(4, Col("الراتب الاساسى")).GetDouble());
        Assert.Equal(20000.0, ws.Cell(4, Col("اجمالي المستحق")).GetDouble());
        Assert.Equal(-24.0, ws.Cell(4, Col("بوفيه")).GetDouble());
        Assert.Equal(-1837.0, ws.Cell(4, Col("التامينات")).GetDouble());
        Assert.Equal(-1861.0, ws.Cell(4, Col("اجمالي الخصومات")).GetDouble());
        Assert.Equal(18139.0, ws.Cell(4, Col("الإجمالى")).GetDouble());

        // totals row = sum of the rows
        Assert.Equal(18139.0 + 28063.0, ws.Cell(6, Col("الإجمالى")).GetDouble());
        Assert.Equal(-124.0, ws.Cell(6, Col("بوفيه")).GetDouble());
    }

    [Fact]
    public async Task Missing_period_returns_nothing()
    {
        var e = await CreateAsync();
        Assert.Null(await e.Svc.GetSheetAsync(99999, null, null));
        Assert.Null(await e.Svc.BuildSheetExcelAsync(99999, null));
    }
}
