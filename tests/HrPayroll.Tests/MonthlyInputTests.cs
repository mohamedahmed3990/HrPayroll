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

public class MonthlyInputTests
{
    private const string RealFile = @"G:\Payroll_Setup.xlsx claude.xlsx";

    private record Env(AppDbContext Db, UnitOfWork Uow, MonthlyInputService Svc, MonthlyInputImportService Import, TestAudit Audit,
                       int PeriodId, Dictionary<string, int> Emp, Dictionary<string, int> Comp);

    /// <summary>Seeded branches and components, three employees (A1, A2, A3 inactive) and an open 2026-11 period.</summary>
    private static async Task<Env> CreateAsync()
    {
        var db = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        await DbSeeder.SeedBranchesAsync(db);
        await DbSeeder.SeedComponentsAsync(db);
        var branch = await db.Branches.FirstAsync();
        foreach (var (code, active) in new[] { ("A1", true), ("A2", true), ("A3", false) })
            db.Employees.Add(new Employee { Code = code, NameAr = "موظف " + code, BranchId = branch.Id, HireDate = new DateTime(2020, 1, 1), IsActive = active });
        await db.SaveChangesAsync();

        var uow = new UnitOfWork(db);
        var audit = new TestAudit();
        var svc = new MonthlyInputService(uow, audit);
        var period = await svc.OpenPeriodAsync(2026, 11);
        return new Env(db, uow, svc, new MonthlyInputImportService(uow, audit), audit, period.Value,
            await db.Employees.ToDictionaryAsync(e => e.Code, e => e.Id),
            await db.PayComponents.ToDictionaryAsync(c => c.Code, c => c.Id));
    }

    private static GridCellDto Cell(Env e, string emp, string comp, decimal amount) =>
        new() { EmployeeId = e.Emp[emp], ComponentId = e.Comp[comp], Amount = amount };

    private static async Task<decimal?> Value(Env e, string emp, string comp) =>
        (await e.Db.MonthlyInputs.FirstOrDefaultAsync(i => i.PeriodId == e.PeriodId && i.EmployeeId == e.Emp[emp] && i.ComponentId == e.Comp[comp]))?.Amount;

    private static MemoryStream Sheet(Action<IXLWorksheet> fill)
    {
        var wb = new XLWorkbook();
        fill(wb.AddWorksheet("s"));
        var ms = new MemoryStream();
        wb.SaveAs(ms);
        ms.Position = 0;
        return ms;
    }

    private static readonly string[] Headers = { "الشهر", "الكود", "اسم الموظف", "عمولة احجار", "بوفيه", "خصم سلفة" };
    private static void Header(IXLWorksheet ws) { for (var i = 0; i < Headers.Length; i++) ws.Cell(1, i + 1).Value = Headers[i]; }
    private static void Row(IXLWorksheet ws, int r, DateTime? month, string code, decimal? stones, decimal? buffet, decimal? loan)
    {
        if (month != null) ws.Cell(r, 1).Value = month.Value;
        ws.Cell(r, 2).Value = code;
        if (stones != null) ws.Cell(r, 4).Value = stones.Value;
        if (buffet != null) ws.Cell(r, 5).Value = buffet.Value;
        if (loan != null) ws.Cell(r, 6).Value = loan.Value;
    }
    private static readonly DateTime Nov = new(2026, 11, 1);
    private static MonthlyImportOptionsDto Real(bool overwrite = true) => new() { DryRun = false, OverwriteExisting = overwrite };

    // ---------- periods ----------

    [Fact]
    public async Task Opening_a_month_is_idempotent_and_validates_the_range()
    {
        var e = await CreateAsync();
        Assert.Equal(e.PeriodId, (await e.Svc.OpenPeriodAsync(2026, 11)).Value);
        Assert.Equal(1, await e.Db.PayrollPeriods.CountAsync());
        Assert.Contains("Err_PeriodInvalid", (await e.Svc.OpenPeriodAsync(2026, 13)).Errors);
        Assert.Contains("Err_PeriodInvalid", (await e.Svc.OpenPeriodAsync(2026, 0)).Errors);
        Assert.Contains("Err_PeriodInvalid", (await e.Svc.OpenPeriodAsync(1999, 5)).Errors);
        Assert.Equal(PeriodStatus.Open, (await e.Svc.GetPeriodAsync(e.PeriodId))!.Status);
    }

    // ---------- grid ----------

    [Fact]
    public async Task Grid_has_one_column_per_active_monthly_component_and_only_active_employees()
    {
        var e = await CreateAsync();
        var grid = (await e.Svc.GetGridAsync(e.PeriodId, null, null))!;

        Assert.Equal(8, grid.Columns.Count);   // stones, diamond, buffet, phone ded, premium, hours penalty, loan, family ins
        Assert.DoesNotContain(grid.Columns, c => c.Code is "basic_salary" or "social_ins_emp");
        Assert.Equal(new[] { "A1", "A2" }, grid.Rows.Select(r => r.Code).ToArray());   // A3 is inactive
    }

    [Fact]
    public async Task Save_adds_updates_removes_and_ignores_unchanged()
    {
        var e = await CreateAsync();
        Assert.Equal(2, (await e.Svc.SaveGridAsync(e.PeriodId, new[] { Cell(e, "A1", "buffet_ded", 24), Cell(e, "A1", "loan_ded", 2000) })).Value);
        Assert.Equal(24m, await Value(e, "A1", "buffet_ded"));

        // change one, repeat one, remove one (zero)
        var changed = await e.Svc.SaveGridAsync(e.PeriodId, new[]
        {
            Cell(e, "A1", "buffet_ded", 30), Cell(e, "A1", "loan_ded", 2000), Cell(e, "A1", "stones_commission", 0)
        });
        Assert.Equal(1, changed.Value);
        Assert.Equal(30m, await Value(e, "A1", "buffet_ded"));

        await e.Svc.SaveGridAsync(e.PeriodId, new[] { Cell(e, "A1", "loan_ded", 0) });
        Assert.Null(await Value(e, "A1", "loan_ded"));

        // a removed entry can be added again (the unique key is free)
        await e.Svc.SaveGridAsync(e.PeriodId, new[] { Cell(e, "A1", "loan_ded", 500) });
        Assert.Equal(500m, await Value(e, "A1", "loan_ded"));
        Assert.Equal(1, await e.Db.MonthlyInputs.CountAsync(i => i.ComponentId == e.Comp["loan_ded"] && i.EmployeeId == e.Emp["A1"]));
    }

    [Fact]
    public async Task Saving_a_filtered_grid_only_touches_the_posted_cells()
    {
        var e = await CreateAsync();
        await e.Svc.SaveGridAsync(e.PeriodId, new[] { Cell(e, "A1", "buffet_ded", 10), Cell(e, "A2", "buffet_ded", 20) });

        // only A1 was on screen (search filter) and posted
        await e.Svc.SaveGridAsync(e.PeriodId, new[] { Cell(e, "A1", "buffet_ded", 11) });

        Assert.Equal(11m, await Value(e, "A1", "buffet_ded"));
        Assert.Equal(20m, await Value(e, "A2", "buffet_ded"));   // not wiped
    }

    [Fact]
    public async Task Invalid_cells_reject_the_whole_save()
    {
        var e = await CreateAsync();
        var good = Cell(e, "A1", "buffet_ded", 5);

        Assert.Contains("Err_NegativeAmount", (await e.Svc.SaveGridAsync(e.PeriodId, new[] { good, Cell(e, "A1", "loan_ded", -1) })).Errors);
        Assert.Contains("Err_ComponentInvalid", (await e.Svc.SaveGridAsync(e.PeriodId, new[] { good, Cell(e, "A1", "basic_salary", 5) })).Errors);   // a fixed component
        Assert.Contains("Err_NotFound", (await e.Svc.SaveGridAsync(e.PeriodId, new[] { good, Cell(e, "A3", "buffet_ded", 5) })).Errors);              // inactive employee
        Assert.Null(await Value(e, "A1", "buffet_ded"));   // the valid cell was not saved either
    }

    [Theory]
    [InlineData(PeriodStatus.Approved)]
    [InlineData(PeriodStatus.Locked)]
    public async Task Approved_or_locked_months_are_read_only(PeriodStatus status)
    {
        var e = await CreateAsync();
        await e.Svc.SaveGridAsync(e.PeriodId, new[] { Cell(e, "A1", "buffet_ded", 24) });
        var p = await e.Db.PayrollPeriods.SingleAsync();
        p.Status = status;
        await e.Db.SaveChangesAsync();

        var result = await e.Svc.SaveGridAsync(e.PeriodId, new[] { Cell(e, "A1", "buffet_ded", 99) });
        Assert.Contains("Err_PeriodClosed", result.Errors);
        Assert.Equal(24m, await Value(e, "A1", "buffet_ded"));

        var import = await e.Import.ImportAsync(Sheet(ws => { Header(ws); Row(ws, 2, Nov, "A1", null, 99, null); }), e.PeriodId, Real());
        Assert.Contains(import.Messages, m => m.Key == "Imp_PeriodClosed");
        Assert.Equal(24m, await Value(e, "A1", "buffet_ded"));
    }

    [Fact]
    public async Task Changing_a_calculated_month_sends_it_back_to_open()
    {
        var e = await CreateAsync();
        var p = await e.Db.PayrollPeriods.SingleAsync();
        p.Status = PeriodStatus.Calculated;
        p.CalculatedAt = DateTime.UtcNow;
        await e.Db.SaveChangesAsync();

        await e.Svc.SaveGridAsync(e.PeriodId, new[] { Cell(e, "A1", "buffet_ded", 5) });
        var after = await e.Db.PayrollPeriods.SingleAsync();
        Assert.Equal(PeriodStatus.Open, after.Status);
        Assert.Null(after.CalculatedAt);

        // saving nothing new must NOT reset a calculated month
        after.Status = PeriodStatus.Calculated;
        await e.Db.SaveChangesAsync();
        await e.Svc.SaveGridAsync(e.PeriodId, new[] { Cell(e, "A1", "buffet_ded", 5) });
        Assert.Equal(PeriodStatus.Calculated, (await e.Db.PayrollPeriods.SingleAsync()).Status);
    }

    [Fact]
    public async Task Grid_totals_add_up_the_displayed_rows()
    {
        var e = await CreateAsync();
        await e.Svc.SaveGridAsync(e.PeriodId, new[] { Cell(e, "A1", "buffet_ded", 24), Cell(e, "A2", "buffet_ded", 100.50m) });
        var grid = (await e.Svc.GetGridAsync(e.PeriodId, null, null))!;
        Assert.Equal(124.50m, grid.Totals[e.Comp["buffet_ded"]]);
        var filtered = (await e.Svc.GetGridAsync(e.PeriodId, null, "A2"))!;
        Assert.Single(filtered.Rows);
        Assert.Equal(100.50m, filtered.Totals[e.Comp["buffet_ded"]]);
    }

    // ---------- import ----------

    [Fact]
    public async Task Import_adds_entries_stores_positive_amounts_and_skips_other_months()
    {
        var e = await CreateAsync();
        var auditBefore = e.Audit.Calls;
        var file = Sheet(ws =>
        {
            Header(ws);
            Row(ws, 2, Nov, "A1", 1500, -24, -2000);                      // deductions as negatives, like the old sheet
            Row(ws, 3, Nov, "A2", null, -184, null);
            Row(ws, 4, new DateTime(2026, 10, 1), "A1", 9999, -9999, null);   // October: not this month
        });
        var report = await e.Import.ImportAsync(file, e.PeriodId, Real());

        Assert.Equal(3, report.RowsRead);
        Assert.Equal(2, report.RowsImported);
        Assert.Equal(1, report.RowsOtherMonth);
        Assert.Equal(4, report.EntriesAdded);
        Assert.Equal(0, report.ErrorCount);
        Assert.Equal(1500m, await Value(e, "A1", "stones_commission"));
        Assert.Equal(24m, await Value(e, "A1", "buffet_ded"));         // -24 stored as 24
        Assert.Equal(2000m, await Value(e, "A1", "loan_ded"));
        Assert.Equal(184m, await Value(e, "A2", "buffet_ded"));
        Assert.Equal(auditBefore + 1, e.Audit.Calls);   // a real import writes exactly one audit entry
    }

    [Fact]
    public async Task Import_reports_bad_rows_and_still_imports_the_good_ones()
    {
        var e = await CreateAsync();
        var file = Sheet(ws =>
        {
            Header(ws);
            Row(ws, 2, Nov, "A1", null, -10, null);        // good
            Row(ws, 3, Nov, "ZZZ", null, -5, null);        // unknown employee
            Row(ws, 4, Nov, "A3", null, -5, null);         // inactive employee
            Row(ws, 5, Nov, "A1", null, -77, null);        // duplicate of row 2
            ws.Cell(6, 1).Value = Nov; ws.Cell(6, 2).Value = "A2"; ws.Cell(6, 5).Value = "abc";   // not a number
            ws.Cell(7, 1).Value = Nov; ws.Cell(7, 4).Value = 5;                                    // no code
        });
        var report = await e.Import.ImportAsync(file, e.PeriodId, Real());

        Assert.Equal(1, report.RowsImported);
        Assert.Equal(5, report.RowsSkipped);
        Assert.Contains(report.Messages, m => m.IsError && m.Row == 3 && m.Key == "Imp_EmployeeUnknown" && m.Arg == "ZZZ");
        Assert.Contains(report.Messages, m => m.IsError && m.Row == 4 && m.Key == "Imp_EmployeeInactive");
        Assert.Contains(report.Messages, m => m.IsError && m.Row == 5 && m.Key == "Imp_DuplicateInFile");
        Assert.Contains(report.Messages, m => m.IsError && m.Row == 6 && m.Key == "Imp_AmountInvalid");
        Assert.Contains(report.Messages, m => m.IsError && m.Row == 7 && m.Key == "Imp_CodeMissing");
        Assert.Equal(10m, await Value(e, "A1", "buffet_ded"));   // the first, valid row won
        Assert.Equal(1, await e.Db.MonthlyInputs.CountAsync());
    }

    [Fact]
    public async Task Import_warns_when_the_sign_is_unexpected_but_uses_the_absolute_value()
    {
        var e = await CreateAsync();
        // buffet is a deduction written as +24; stones is an earning written as -5
        var report = await e.Import.ImportAsync(Sheet(ws => { Header(ws); Row(ws, 2, Nov, "A1", -5, 24, null); }), e.PeriodId, Real());

        Assert.Equal(2, report.Messages.Count(m => m.Key == "Imp_SignWarning"));
        Assert.Equal(0, report.ErrorCount);
        Assert.Equal(24m, await Value(e, "A1", "buffet_ded"));
        Assert.Equal(5m, await Value(e, "A1", "stones_commission"));
    }

    [Fact]
    public async Task Dry_run_reports_but_saves_nothing_and_writes_no_audit()
    {
        var e = await CreateAsync();
        var auditBefore = e.Audit.Calls;   // opening the period already logged one entry
        var report = await e.Import.ImportAsync(Sheet(ws => { Header(ws); Row(ws, 2, Nov, "A1", null, -10, null); }), e.PeriodId,
            new MonthlyImportOptionsDto { DryRun = true });

        Assert.Equal(1, report.EntriesAdded);
        Assert.True(report.DryRun);
        Assert.Equal(0, await e.Db.MonthlyInputs.CountAsync());
        Assert.Equal(auditBefore, e.Audit.Calls);
    }

    [Fact]
    public async Task Overwrite_option_controls_what_happens_to_existing_values()
    {
        var e = await CreateAsync();
        await e.Svc.SaveGridAsync(e.PeriodId, new[] { Cell(e, "A1", "buffet_ded", 10) });

        var keep = await e.Import.ImportAsync(Sheet(ws => { Header(ws); Row(ws, 2, Nov, "A1", null, -50, null); }), e.PeriodId, Real(overwrite: false));
        Assert.Equal(10m, await Value(e, "A1", "buffet_ded"));
        Assert.Contains(keep.Messages, m => m.Key == "Imp_ValueKept");
        Assert.Equal(1, keep.EntriesUnchanged);

        var over = await e.Import.ImportAsync(Sheet(ws => { Header(ws); Row(ws, 2, Nov, "A1", null, -50, null); }), e.PeriodId, Real(overwrite: true));
        Assert.Equal(50m, await Value(e, "A1", "buffet_ded"));
        Assert.Equal(1, over.EntriesUpdated);

        var same = await e.Import.ImportAsync(Sheet(ws => { Header(ws); Row(ws, 2, Nov, "A1", null, -50, null); }), e.PeriodId, Real());
        Assert.Equal(1, same.EntriesUnchanged);
        Assert.Equal(0, same.EntriesUpdated);
    }

    [Fact]
    public async Task An_explicit_zero_clears_an_existing_entry_and_a_blank_leaves_it()
    {
        var e = await CreateAsync();
        await e.Svc.SaveGridAsync(e.PeriodId, new[] { Cell(e, "A1", "buffet_ded", 10), Cell(e, "A1", "loan_ded", 300) });

        var report = await e.Import.ImportAsync(Sheet(ws => { Header(ws); Row(ws, 2, Nov, "A1", null, 0, null); }), e.PeriodId, Real());   // buffet = 0, loan blank
        Assert.Equal(1, report.EntriesRemoved);
        Assert.Null(await Value(e, "A1", "buffet_ded"));
        Assert.Equal(300m, await Value(e, "A1", "loan_ded"));
    }

    [Fact]
    public async Task Month_cell_variants_are_understood()
    {
        var e = await CreateAsync();
        var file = Sheet(ws =>
        {
            Header(ws);
            ws.Cell(2, 1).Value = 46327;            ws.Cell(2, 2).Value = "A1"; ws.Cell(2, 5).Value = -1;   // Excel serial for 2026-11-01
            ws.Cell(3, 1).Value = "2026-11";        ws.Cell(3, 2).Value = "A2"; ws.Cell(3, 5).Value = -2;   // text
            ws.Cell(4, 1).Value = "not a month";    ws.Cell(4, 2).Value = "A1"; ws.Cell(4, 5).Value = -3;   // invalid
        });
        var report = await e.Import.ImportAsync(file, e.PeriodId, Real());

        Assert.Equal(1m, await Value(e, "A1", "buffet_ded"));
        Assert.Equal(2m, await Value(e, "A2", "buffet_ded"));
        Assert.Contains(report.Messages, m => m.IsError && m.Row == 4 && m.Key == "Imp_MonthInvalid");
    }

    [Fact]
    public async Task A_blank_month_cell_means_this_period_and_a_missing_month_column_is_allowed()
    {
        var e = await CreateAsync();
        var noMonthCell = await e.Import.ImportAsync(Sheet(ws => { Header(ws); Row(ws, 2, null, "A1", null, -9, null); }), e.PeriodId, Real());
        Assert.Equal(1, noMonthCell.EntriesAdded);

        var noColumn = await e.Import.ImportAsync(Sheet(ws =>
        {
            ws.Cell(1, 1).Value = "الكود"; ws.Cell(1, 2).Value = "بوفيه";
            ws.Cell(2, 1).Value = "A2"; ws.Cell(2, 2).Value = -4;
        }), e.PeriodId, Real());
        Assert.Equal(1, noColumn.EntriesAdded);
        Assert.Equal(4m, await Value(e, "A2", "buffet_ded"));
    }

    [Fact]
    public async Task Wrong_files_are_reported()
    {
        var e = await CreateAsync();
        Assert.True((await e.Import.ImportAsync(new MemoryStream(new byte[] { 1, 2, 3 }), e.PeriodId, Real())).FileUnreadable);

        // the fixed-data sheet (has a code column but no monthly component column) is not a monthly sheet
        var fixedOnly = await e.Import.ImportAsync(Sheet(ws =>
        {
            ws.Cell(1, 1).Value = "الكود"; ws.Cell(1, 2).Value = "الراتب الاساسى"; ws.Cell(2, 1).Value = "A1"; ws.Cell(2, 2).Value = 100;
        }), e.PeriodId, Real());
        Assert.Contains(fixedOnly.Messages, m => m.Key == "Imp_NoMonthlySheet");

        Assert.Contains((await e.Import.ImportAsync(Sheet(ws => Header(ws)), 99999, Real())).Messages, m => m.Key == "Err_NotFound");
    }

    [Fact]
    public async Task Imported_month_is_picked_up_with_english_header_names_too()
    {
        var e = await CreateAsync();
        var report = await e.Import.ImportAsync(Sheet(ws =>
        {
            ws.Cell(1, 1).Value = "الكود"; ws.Cell(1, 2).Value = "Loan deduction";
            ws.Cell(2, 1).Value = "A1"; ws.Cell(2, 2).Value = -700;
        }), e.PeriodId, Real());
        Assert.Equal(1, report.EntriesAdded);
        Assert.Equal(700m, await Value(e, "A1", "loan_ded"));
    }

    // ---------- template round trip ----------

    [Fact]
    public async Task Downloaded_template_can_be_imported_back_without_changing_anything()
    {
        var e = await CreateAsync();
        await e.Svc.SaveGridAsync(e.PeriodId, new[]
        {
            Cell(e, "A1", "stones_commission", 1500.25m), Cell(e, "A1", "buffet_ded", 24), Cell(e, "A2", "loan_ded", 33170)
        });

        var bytes = (await e.Svc.BuildTemplateAsync(e.PeriodId))!;
        var report = await e.Import.ImportAsync(new MemoryStream(bytes), e.PeriodId, Real());

        Assert.Equal(0, report.ErrorCount);
        Assert.Equal(0, report.Messages.Count(m => m.Key == "Imp_SignWarning"));   // the template uses the old sheet's sign convention
        Assert.Equal(3, report.EntriesUnchanged);
        Assert.Equal(0, report.EntriesAdded + report.EntriesUpdated + report.EntriesRemoved);
        Assert.Equal(2, report.RowsImported);   // A1 and A2; A3 is inactive and not exported
    }

    [Fact]
    public async Task Template_writes_deductions_as_negatives()
    {
        var e = await CreateAsync();
        await e.Svc.SaveGridAsync(e.PeriodId, new[] { Cell(e, "A1", "stones_commission", 100), Cell(e, "A1", "buffet_ded", 24) });
        using var wb = new XLWorkbook(new MemoryStream((await e.Svc.BuildTemplateAsync(e.PeriodId))!));
        var ws = wb.Worksheet(1);

        int Col(string header) => ws.Row(1).CellsUsed().First(c => c.GetString() == header).Address.ColumnNumber;
        Assert.Equal(100.0, ws.Cell(2, Col("عمولة احجار")).GetDouble());
        Assert.Equal(-24.0, ws.Cell(2, Col("بوفيه")).GetDouble());
        Assert.Equal("A1", ws.Cell(2, Col("الكود")).GetString());
    }

    // ---------- the real workbook ----------

    // Runs against the real workbook when it is present on this machine (silently passes otherwise).
    [Fact]
    public async Task Real_workbook_monthly_sheet_imports_november_2026()
    {
        if (!File.Exists(RealFile)) return;
        var e = await CreateAsync();   // creates the 2026-11 period; the three test employees are irrelevant

        // employees first (the monthly sheet refers to their codes)
        await using (var fs1 = new FileStream(RealFile, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
            await new EmployeeImportService(e.Uow, e.Audit).ImportAsync(fs1, new ImportOptionsDto { EffectiveFrom = Nov, DryRun = false });

        await using var fs = new FileStream(RealFile, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        var report = await e.Import.ImportAsync(fs, e.PeriodId, Real());

        var errors = report.Messages.Where(m => m.IsError).Select(m => $"row {m.Row}: {m.Key} [{m.Arg}]").ToList();
        Assert.True(errors.Count == 0, "Import errors: " + string.Join(" | ", errors));
        Assert.Equal(12, report.RowsImported);
        Assert.Equal(0, report.RowsOtherMonth);
        Assert.Equal(33, report.EntriesAdded);

        // spot checks against the sheet (deductions are negative there)
        decimal V(string emp, string comp) => e.Db.MonthlyInputs.Include(i => i.Employee).Include(i => i.Component)
            .Single(i => i.Employee.Code == emp && i.Component.Code == comp).Amount;
        Assert.Equal(24m, V("13103", "buffet_ded"));
        Assert.Equal(305.34m, V("13103", "phone_ded"));
        Assert.Equal(1358.98m, V("13103", "premium_card"));
        Assert.Equal(2000m, V("13103", "loan_ded"));
        Assert.Equal(33170m, V("40062", "loan_ded"));
        Assert.Equal(2000m, V("40062", "family_ins"));
        Assert.Equal(93.57m, V("40045", "phone_ded"));
    }
}
