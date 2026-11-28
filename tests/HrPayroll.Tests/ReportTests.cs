using ClosedXML.Excel;
using HrPayroll.BLL.Dtos;
using HrPayroll.BLL.Services;
using HrPayroll.DAL.Data;
using HrPayroll.DAL.Entities;
using HrPayroll.DAL.Enums;
using HrPayroll.DAL.Repositories;
using HrPayroll.DAL.Seed;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace HrPayroll.Tests;

public class ReportTests
{
    private record Env(AppDbContext Db, UnitOfWork Uow, PayrollService Payroll, ReportService Reports, DashboardService Dashboard,
                       int PeriodId, Employee A, Employee B, Employee C, Dictionary<string, int> Comp);

    // Three employees in two branches, November 2026 calculated:
    //   A (branch 1): basic 5000 + phone 300, loan 777, insured 10000 (insurance 1100)  -> gross 5300, deductions 1877, net 3423
    //   B (branch 2): basic 9000 + stones 1234.50, insured 20000 (insurance 2200)       -> gross 10234.50, deductions 2200, net 8034.50
    //   C (branch 1): basic 4000, insured 0                                              -> gross 4000, deductions 0, net 4000
    private static async Task<Env> CreateAsync(bool calculate = true)
    {
        var db = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        await DbSeeder.SeedBranchesAsync(db);
        await DbSeeder.SeedComponentsAsync(db);
        var uow = new UnitOfWork(db);
        var comp = await db.PayComponents.ToDictionaryAsync(c => c.Code, c => c.Id);
        var branches = await db.Branches.OrderBy(b => b.Id).Take(2).ToListAsync();

        Employee Make(string code, Branch b, decimal insured) => new()
        {
            Code = code, NameAr = "موظف " + code, NameEn = "Employee " + code, BranchId = b.Id, HireDate = new DateTime(2021, 1, 1), InsuredSalary = insured
        };
        var a = Make("A", branches[0], 10000); var b2 = Make("B", branches[1], 20000); var c = Make("C", branches[0], 0);
        db.Employees.AddRange(a, b2, c);
        var period = new PayrollPeriod { Year = 2026, Month = 11 };
        db.PayrollPeriods.Add(period);
        await db.SaveChangesAsync();

        void Fixed(Employee e, string code, decimal amt) => db.EmployeeComponents.Add(new EmployeeComponent { EmployeeId = e.Id, ComponentId = comp[code], Amount = amt, EffectiveFrom = new DateTime(2026, 1, 1) });
        void Monthly(Employee e, string code, decimal amt) => db.MonthlyInputs.Add(new MonthlyInput { PeriodId = period.Id, EmployeeId = e.Id, ComponentId = comp[code], Amount = amt });
        Fixed(a, "basic_salary", 5000); Fixed(a, "phone_allowance", 300); Monthly(a, "loan_ded", 777);
        Fixed(b2, "basic_salary", 9000); Monthly(b2, "stones_commission", 1234.5m);
        Fixed(c, "basic_salary", 4000);
        await db.SaveChangesAsync();

        var payroll = new PayrollService(uow, new TestAudit(), new FakeUser());
        if (calculate) await payroll.CalculateAsync(period.Id);
        return new Env(db, uow, payroll, new ReportService(uow), new DashboardService(uow), period.Id, a, b2, c, comp);
    }

    private static decimal Num(object? v) => v switch { decimal d => d, int i => i, Pct p => p.Value, _ => throw new InvalidOperationException($"not a number: {v}") };

    // ---------- branch summary ----------

    [Fact]
    public async Task Branch_summary_groups_by_branch_and_totals_match_the_payroll()
    {
        var e = await CreateAsync();
        var report = (await e.Reports.BranchSummaryAsync(e.PeriodId))!;
        var rows = report.Sections.Single().Rows;

        Assert.Equal(3, rows.Count);                         // two branches + total
        var branch1 = rows.First(r => !r.IsTotal && Num(r.Cells[1]) == 2);       // A and C
        Assert.Equal(9300m, Num(branch1.Cells[2]));          // gross 5300 + 4000
        Assert.Equal(1877m, Num(branch1.Cells[3]));
        Assert.Equal(7423m, Num(branch1.Cells[4]));          // net 3423 + 4000
        Assert.Equal(3711.50m, Num(branch1.Cells[5]));       // average net

        var total = rows.Single(r => r.IsTotal);
        Assert.Equal(3m, Num(total.Cells[1]));
        Assert.Equal(19534.50m, Num(total.Cells[2]));
        Assert.Equal(4077m, Num(total.Cells[3]));
        Assert.Equal(15457.50m, Num(total.Cells[4]));
        // and it equals the payroll sheet's totals
        var sheet = (await e.Payroll.GetSheetAsync(e.PeriodId, null, null))!;
        Assert.Equal(sheet.TotalNet, Num(total.Cells[4]));
        Assert.Equal(sheet.TotalGross, Num(total.Cells[2]));
    }

    [Fact]
    public async Task A_month_that_is_not_approved_is_marked_provisional_and_an_approved_one_is_not()
    {
        var e = await CreateAsync();
        Assert.Contains((await e.Reports.BranchSummaryAsync(e.PeriodId))!.Notes, n => n.Resource == "ReportProvisional");
        await e.Payroll.ApproveAsync(e.PeriodId);
        Assert.DoesNotContain((await e.Reports.BranchSummaryAsync(e.PeriodId))!.Notes, n => n.Resource == "ReportProvisional");
    }

    [Fact]
    public async Task Unknown_month_gives_no_report_and_an_uncalculated_month_gives_an_empty_one()
    {
        var e = await CreateAsync(calculate: false);
        Assert.Null(await e.Reports.BranchSummaryAsync(99999));
        Assert.Null(await e.Reports.ComponentSummaryAsync(99999));
        Assert.Null(await e.Reports.CompanyCostAsync(99999));
        var empty = (await e.Reports.BranchSummaryAsync(e.PeriodId))!;
        Assert.True(empty.IsEmpty);
        Assert.Empty(await e.Reports.GetPeriodOptionsAsync());   // nothing to choose from yet
    }

    // ---------- component summary ----------

    [Fact]
    public async Task Component_summary_splits_earnings_and_deductions_and_each_section_adds_up()
    {
        var e = await CreateAsync();
        var report = (await e.Reports.ComponentSummaryAsync(e.PeriodId))!;
        Assert.Equal(2, report.Sections.Count);
        var earnings = report.Sections[0].Rows;
        var deductions = report.Sections[1].Rows;

        Assert.Equal(19534.50m, Num(earnings.Single(r => r.IsTotal).Cells[2]));
        Assert.Equal(4077m, Num(deductions.Single(r => r.IsTotal).Cells[2]));
        Assert.Equal(earnings.Where(r => !r.IsTotal).Sum(r => Num(r.Cells[2])), Num(earnings.Single(r => r.IsTotal).Cells[2]));
        Assert.Equal(deductions.Where(r => !r.IsTotal).Sum(r => Num(r.Cells[2])), Num(deductions.Single(r => r.IsTotal).Cells[2]));

        // basic salary: all three employees, 18000 of 19534.50 = 92.1 percent
        var basic = earnings.First(r => !r.IsTotal);
        Assert.Equal(3m, Num(basic.Cells[1]));
        Assert.Equal(18000m, Num(basic.Cells[2]));
        Assert.Equal(92.1m, Num(basic.Cells[3]));
        // insurance is the biggest deduction: A 1100 + B 2200
        var insurance = deductions.Single(r => !r.IsTotal && Num(r.Cells[1]) == 2 && Num(r.Cells[2]) == 3300m);
        Assert.Equal(80.9m, Num(insurance.Cells[3]));   // 3300 / 4077
    }

    // ---------- trend ----------

    [Fact]
    public async Task Trend_lists_only_months_with_payslips_and_totals_them()
    {
        var e = await CreateAsync();
        // a second month with a payslip, and a third that was opened but never calculated
        var dec = new PayrollPeriod { Year = 2026, Month = 12, Status = PeriodStatus.Approved };
        var jan = new PayrollPeriod { Year = 2026, Month = 1 };
        e.Db.PayrollPeriods.AddRange(dec, jan);
        await e.Db.SaveChangesAsync();
        e.Db.Payslips.Add(new Payslip { PeriodId = dec.Id, EmployeeId = e.A.Id, EmployeeCode = "A", EmployeeNameAr = "x", BranchNameAr = "x", Gross = 100, TotalDeductions = 10, Net = 90 });
        await e.Db.SaveChangesAsync();

        var report = await e.Reports.MonthlyTrendAsync(2026);
        var rows = report.Sections.Single().Rows;

        Assert.Equal(3, rows.Count);                                  // Nov, Dec and the total; January has no payslips
        Assert.Equal("Month.11", ((Key)rows[0].Cells[0]!).Resource);
        Assert.Equal("Month.12", ((Key)rows[1].Cells[0]!).Resource);
        Assert.Equal(19634.50m, Num(rows[2].Cells[3]));
        Assert.Equal(15547.50m, Num(rows[2].Cells[5]));
        Assert.Contains(report.Notes, n => n.Resource == "ReportProvisional");   // November is only calculated
        Assert.True((await e.Reports.MonthlyTrendAsync(2020)).IsEmpty);
        Assert.Equal(new[] { 2026 }, (await e.Reports.GetYearsAsync()).ToArray());
    }

    // ---------- company cost ----------

    [Fact]
    public async Task Company_cost_adds_the_insurance_share_in_effect_at_the_end_of_the_month()
    {
        var e = await CreateAsync();
        void Share(Employee emp, DateTime from, decimal social, decimal medical) =>
            e.Db.EmployeeCompanyShares.Add(new EmployeeCompanyShare { EmployeeId = emp.Id, EffectiveFrom = from, SocialInsShare = social, MedicalInsShare = medical });
        Share(e.A, new DateTime(2026, 1, 1), 1762.5m, 733m);
        Share(e.A, new DateTime(2026, 11, 15), 1800m, 750m);     // starts in November: applies to all of November
        Share(e.A, new DateTime(2026, 12, 1), 9999m, 9999m);     // starts in December: must not apply to November
        Share(e.B, new DateTime(2026, 1, 1), 1762.5m, 926m);
        await e.Db.SaveChangesAsync();                           // C has no share at all

        var report = (await e.Reports.CompanyCostAsync(e.PeriodId))!;
        var byEmployee = report.Sections[1].Rows;

        var a = byEmployee.Single(r => !r.IsTotal && (string)r.Cells[0]! == "A");
        Assert.Equal(1800m, Num(a.Cells[4]));
        Assert.Equal(750m, Num(a.Cells[5]));
        Assert.Equal(5300m + 1800m + 750m, Num(a.Cells[6]));

        var c = byEmployee.Single(r => !r.IsTotal && (string)r.Cells[0]! == "C");
        Assert.Equal(0m, Num(c.Cells[4]));
        Assert.Contains(report.Notes, n => n.Resource == "CompanyCostMissingShare" && (int)n.Arg! == 1);

        var total = byEmployee.Single(r => r.IsTotal);
        Assert.Equal(19534.50m, Num(total.Cells[3]));                       // gross
        Assert.Equal(1800m + 1762.5m, Num(total.Cells[4]));
        Assert.Equal(750m + 926m, Num(total.Cells[5]));
        Assert.Equal(19534.50m + 3562.5m + 1676m, Num(total.Cells[6]));     // total cost

        // the branch section agrees with the employee section
        var branchTotal = report.Sections[0].Rows.Single(r => r.IsTotal);
        Assert.Equal(Num(total.Cells[6]), Num(branchTotal.Cells[5]));
        Assert.Contains(report.Notes, n => n.Resource == "CompanyCostNote");
    }

    // ---------- selectors ----------

    [Fact]
    public async Task Period_options_are_months_with_payslips_newest_first()
    {
        var e = await CreateAsync();
        var oct = new PayrollPeriod { Year = 2026, Month = 10, Status = PeriodStatus.Locked };
        e.Db.PayrollPeriods.Add(oct);
        await e.Db.SaveChangesAsync();
        e.Db.Payslips.Add(new Payslip { PeriodId = oct.Id, EmployeeId = e.A.Id, EmployeeCode = "A", EmployeeNameAr = "x", BranchNameAr = "x" });
        await e.Db.SaveChangesAsync();

        Assert.Equal(new[] { 11, 10 }, (await e.Reports.GetPeriodOptionsAsync()).Select(p => p.Month).ToArray());
    }

    // ---------- excel export ----------

    [Fact]
    public async Task Excel_export_keeps_numbers_as_numbers_and_translates_headers()
    {
        var e = await CreateAsync();
        var report = (await e.Reports.BranchSummaryAsync(e.PeriodId))!;
        string T(string key, object? arg) => "<" + key + ">";

        var bytes = ReportExporter.ToExcel(report, T);
        using var wb = new XLWorkbook(new MemoryStream(bytes));
        var ws = wb.Worksheet(1);

        Assert.Equal("<Report.BranchSummary>", ws.Cell(1, 1).GetString());
        Assert.Equal("<Month.11> 2026", ws.Cell(2, 1).GetString());
        // header row = row 4 (title, month, blank, headers)
        Assert.Equal("<Branch>", ws.Cell(4, 1).GetString());
        Assert.Equal("<Net>", ws.Cell(4, 5).GetString());
        // total row is numeric, not text
        var totalRow = Enumerable.Range(5, 10).First(r => ws.Cell(r, 1).GetString() == "<Total>");
        Assert.Equal(15457.5, ws.Cell(totalRow, 5).GetDouble());
        Assert.Equal(XLDataType.Number, ws.Cell(totalRow, 5).DataType);
        Assert.Equal(3.0, ws.Cell(totalRow, 2).GetDouble());
    }

    [Fact]
    public async Task Excel_export_writes_percentages_as_percent_values_and_sheet_names_are_valid()
    {
        var e = await CreateAsync();
        var report = (await e.Reports.ComponentSummaryAsync(e.PeriodId))!;
        var bytes = ReportExporter.ToExcel(report, (k, a) => k);
        using var wb = new XLWorkbook(new MemoryStream(bytes));
        var ws = wb.Worksheet(1);

        Assert.True(ws.Name.Length <= 31);
        Assert.DoesNotContain(ws.Name, c => ":\\/?*[]".Contains(c));
        // the percent column holds fractions (0.921 shown as 92.1%), so Excel can sum and format them
        var pctCell = ws.CellsUsed().First(c => c.Style.NumberFormat.Format == "0.0%");
        Assert.InRange(pctCell.GetDouble(), 0, 1);
    }

    // ---------- dashboard ----------

    [Fact]
    public async Task Dashboard_fills_only_what_the_caller_may_see()
    {
        var e = await CreateAsync();

        var none = await e.Dashboard.GetAsync(includeEmployees: false, includePayroll: false);
        Assert.Null(none.ActiveEmployees);
        Assert.Null(none.Latest);
        Assert.Empty(none.Trend);

        var staff = await e.Dashboard.GetAsync(includeEmployees: true, includePayroll: false);
        Assert.Equal(3, staff.ActiveEmployees);
        Assert.Equal(await e.Db.Branches.CountAsync(b => b.IsActive), staff.Branches);
        Assert.Null(staff.Latest);

        var payroll = await e.Dashboard.GetAsync(includeEmployees: false, includePayroll: true);
        Assert.Null(payroll.ActiveEmployees);
        Assert.Equal(15457.50m, payroll.Latest!.Net);
    }

    [Fact]
    public async Task Dashboard_latest_trend_and_pending_months()
    {
        var e = await CreateAsync();
        e.Db.Employees.Add(new Employee { Code = "OFF", NameAr = "x", BranchId = e.A.BranchId, HireDate = DateTime.Today, IsActive = false });
        // an older approved month with one payslip, and a newer month that is open and empty
        var oct = new PayrollPeriod { Year = 2026, Month = 10, Status = PeriodStatus.Locked };
        var dec = new PayrollPeriod { Year = 2026, Month = 12, Status = PeriodStatus.Open };
        e.Db.PayrollPeriods.AddRange(oct, dec);
        await e.Db.SaveChangesAsync();
        e.Db.Payslips.Add(new Payslip { PeriodId = oct.Id, EmployeeId = e.A.Id, EmployeeCode = "A", EmployeeNameAr = "x", BranchNameAr = "x", Gross = 100, Net = 90 });
        await e.Db.SaveChangesAsync();

        var d = await e.Dashboard.GetAsync(true, true);

        Assert.Equal(3, d.ActiveEmployees);                                    // the inactive one is not counted
        Assert.Equal(11, d.Latest!.Month);                                     // newest month WITH payslips (December has none)
        Assert.Equal(3, d.Latest.Employees);
        Assert.Equal(0, d.Latest.NegativeNetCount);                            // nobody has a negative net in this data
        Assert.Equal(new[] { 10, 11 }, d.Trend.Select(t => t.Month).ToArray());                        // oldest first
        Assert.Equal(new[] { 12, 11 }, d.Pending.Select(p => p.Month).ToArray());                      // open + calculated, newest first
        Assert.Equal(PeriodStatus.Open, d.Pending[0].Status);
    }

    [Fact]
    public async Task Dashboard_counts_negative_nets_and_warnings()
    {
        var e = await CreateAsync();
        e.Db.MonthlyInputs.Add(new MonthlyInput { PeriodId = e.PeriodId, EmployeeId = e.C.Id, ComponentId = e.Comp["loan_ded"], Amount = 99999 });
        await e.Db.SaveChangesAsync();
        await e.Payroll.CalculateAsync(e.PeriodId);

        var d = await e.Dashboard.GetAsync(false, true);
        Assert.Equal(1, d.Latest!.NegativeNetCount);
        Assert.True(d.Latest.WarningCount >= 1);
    }
}
