using ClosedXML.Excel;
using HrPayroll.BLL.Dtos;
using HrPayroll.BLL.Services;
using HrPayroll.BLL.Services.Interfaces;
using HrPayroll.DAL.Data;
using HrPayroll.DAL.Entities;
using HrPayroll.DAL.Repositories;
using HrPayroll.DAL.Seed;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace HrPayroll.Tests;

internal class TestAudit : IAuditService
{
    public int Calls { get; private set; }
    public Task LogAsync(string action, string entityName, string? entityId = null, object? oldValues = null,
                         object? newValues = null, string? userId = null, string? userName = null)
    {
        Calls++;
        return Task.CompletedTask;
    }
}

public class ImportTests
{
    private const string RealFile = @"G:\Payroll_Setup.xlsx claude.xlsx";

    private static async Task<(AppDbContext Db, UnitOfWork Uow, EmployeeImportService Svc, TestAudit Audit)> CreateAsync()
    {
        var db = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        await DbSeeder.SeedBranchesAsync(db);
        await DbSeeder.SeedComponentsAsync(db);
        var uow = new UnitOfWork(db);
        var audit = new TestAudit();
        return (db, uow, new EmployeeImportService(uow, audit), audit);
    }

    private static MemoryStream Workbook(Action<IXLWorksheet> fill)
    {
        var wb = new XLWorkbook();
        fill(wb.AddWorksheet("data"));
        var ms = new MemoryStream();
        wb.SaveAs(ms);
        ms.Position = 0;
        return ms;
    }

    private static readonly string[] Headers =
    {
        "الكود", "اسم الموظف", "الفرع", "تاريخ التعيين", "الراتب التأميني",
        "الراتب الاساسى", "بدل بنزين", "تحمل الشركة", "صندوق تكافل", "الضرائب", "عمود غير معروف"
    };

    private static void Header(IXLWorksheet ws)
    {
        for (var i = 0; i < Headers.Length; i++) ws.Cell(1, i + 1).Value = Headers[i];
    }

    private static MemoryStream Sample() => Workbook(ws =>
    {
        Header(ws);
        // row 2: numeric code, real date, deductions written as negatives (like the Excel)
        ws.Cell(2, 1).Value = 13103;
        ws.Cell(2, 2).Value = "شادى نبيل";
        ws.Cell(2, 3).Value = "فرع التجمع (90)";
        ws.Cell(2, 4).Value = new DateTime(2005, 7, 5);
        ws.Cell(2, 5).Value = 16700;
        ws.Cell(2, 6).Value = 2000;
        ws.Cell(2, 8).Value = 2291.66;
        ws.Cell(2, 9).Value = -100;
        ws.Cell(2, 10).Value = -2291.66;
        // row 3: text code, date as an Excel serial number
        ws.Cell(3, 1).Value = "40015";
        ws.Cell(3, 2).Value = "احمد صلاح";
        ws.Cell(3, 3).Value = "فرع الكوربة";
        ws.Cell(3, 4).Value = 40166;
        ws.Cell(3, 5).Value = 16700;
        ws.Cell(3, 6).Value = 1000;
        // row 4: unknown branch -> error
        ws.Cell(4, 1).Value = "99999";
        ws.Cell(4, 2).Value = "بدون فرع";
        ws.Cell(4, 3).Value = "فرع غير موجود";
        ws.Cell(4, 4).Value = new DateTime(2020, 1, 1);
        ws.Cell(4, 5).Value = 1000;
        // row 5: duplicate of row 2 -> error
        ws.Cell(5, 1).Value = 13103;
        ws.Cell(5, 2).Value = "مكرر";
        ws.Cell(5, 3).Value = "فرع الكوربة";
        ws.Cell(5, 4).Value = new DateTime(2020, 1, 1);
        ws.Cell(5, 5).Value = 1000;
    });

    private static ImportOptionsDto Real(bool update = false) =>
        new() { EffectiveFrom = new DateTime(2026, 11, 1), DryRun = false, UpdateExisting = update };

    [Fact]
    public async Task Imports_valid_rows_and_reports_the_bad_ones()
    {
        var (db, _, svc, audit) = await CreateAsync();
        var report = await svc.ImportAsync(Sample(), Real());

        Assert.Equal(2, report.Created);
        Assert.Equal(2, report.Skipped);
        Assert.Contains(report.Messages, m => m.IsError && m.Key == "Imp_BranchUnknown" && m.Row == 4);
        Assert.Contains(report.Messages, m => m.IsError && m.Key == "Imp_DuplicateInFile" && m.Row == 5);
        Assert.Contains(report.Messages, m => m.Key == "Imp_UnknownColumn" && m.Arg == "عمود غير معروف");
        Assert.Equal(1, audit.Calls);

        var emp = await db.Employees.SingleAsync(e => e.Code == "13103");
        Assert.Equal(new DateTime(2005, 7, 5), emp.HireDate);
        Assert.Equal(16700m, emp.InsuredSalary);

        var serial = await db.Employees.SingleAsync(e => e.Code == "40015");
        Assert.Equal(new DateTime(2009, 12, 19), serial.HireDate);   // serial 40166 (40179 is 2010-01-01)
    }

    [Fact]
    public async Task Deductions_are_stored_as_positive_amounts_with_the_effective_date()
    {
        var (db, _, svc, _) = await CreateAsync();
        await svc.ImportAsync(Sample(), Real());

        var rows = await db.EmployeeComponents.Include(r => r.Component).Include(r => r.Employee)
                           .Where(r => r.Employee.Code == "13103").ToListAsync();
        decimal Amount(string code) => rows.Single(r => r.Component.Code == code).Amount;

        Assert.Equal(2000m, Amount("basic_salary"));
        Assert.Equal(2291.66m, Amount("company_borne_tax"));
        Assert.Equal(100m, Amount("takaful_fund"));          // -100 in the sheet
        Assert.Equal(2291.66m, Amount("income_tax"));        // -2291.66 in the sheet
        Assert.All(rows, r => Assert.Equal(new DateTime(2026, 11, 1), r.EffectiveFrom));
        Assert.DoesNotContain(rows, r => r.Component.Code == "fuel_allowance");   // blank cell => nothing set
    }

    [Fact]
    public async Task Dry_run_reports_but_saves_nothing_and_writes_no_audit()
    {
        var (db, _, svc, audit) = await CreateAsync();
        var report = await svc.ImportAsync(Sample(), new ImportOptionsDto { EffectiveFrom = new DateTime(2026, 11, 1), DryRun = true });

        Assert.Equal(2, report.Created);
        Assert.True(report.DryRun);
        Assert.Equal(0, await db.Employees.CountAsync());
        Assert.Equal(0, await db.EmployeeComponents.CountAsync());
        Assert.Equal(0, audit.Calls);
    }

    [Fact]
    public async Task Existing_employees_are_skipped_unless_update_is_chosen()
    {
        var (db, _, svc, _) = await CreateAsync();
        await svc.ImportAsync(Sample(), Real());

        var second = await svc.ImportAsync(Sample(), Real(update: false));
        Assert.Equal(0, second.Created);
        Assert.Contains(second.Messages, m => m.Key == "Imp_ExistingSkipped");

        var third = await svc.ImportAsync(Sample(), Real(update: true));
        Assert.Equal(2, third.Updated);
        Assert.Equal(0, third.ComponentValues);                  // same values on the same date => no new history rows
        Assert.Equal(2, await db.Employees.CountAsync());
    }

    [Fact]
    public async Task Reimporting_with_a_later_date_adds_history_not_duplicates()
    {
        var (db, _, svc, _) = await CreateAsync();
        await svc.ImportAsync(Sample(), Real());

        var wb = Workbook(ws =>
        {
            Header(ws);
            ws.Cell(2, 1).Value = 13103; ws.Cell(2, 2).Value = "شادى نبيل"; ws.Cell(2, 3).Value = "فرع التجمع (90)";
            ws.Cell(2, 4).Value = new DateTime(2005, 7, 5); ws.Cell(2, 5).Value = 16700;
            ws.Cell(2, 6).Value = 2500;                          // raise
        });
        var report = await svc.ImportAsync(wb, new ImportOptionsDto { EffectiveFrom = new DateTime(2027, 1, 1), DryRun = false, UpdateExisting = true });

        Assert.Equal(1, report.ComponentValues);
        var basic = await db.EmployeeComponents.Include(r => r.Component)
                            .Where(r => r.Component.Code == "basic_salary" && r.Employee.Code == "13103")
                            .OrderBy(r => r.EffectiveFrom).ToListAsync();
        Assert.Equal(2, basic.Count);
        Assert.Equal(new DateTime(2026, 12, 31), basic[0].EffectiveTo);
        Assert.Equal(2500m, basic[1].Amount);
    }

    [Fact]
    public async Task Garbage_file_is_reported_as_unreadable()
    {
        var (_, _, svc, _) = await CreateAsync();
        var report = await svc.ImportAsync(new MemoryStream(new byte[] { 1, 2, 3, 4 }), Real());
        Assert.True(report.FileUnreadable);
    }

    [Fact]
    public async Task Workbook_without_the_required_columns_is_rejected()
    {
        var (_, _, svc, _) = await CreateAsync();
        var report = await svc.ImportAsync(Workbook(ws => { ws.Cell(1, 1).Value = "a"; ws.Cell(1, 2).Value = "b"; }), Real());
        Assert.Contains(report.Messages, m => m.IsError && m.Key == "Imp_NoSheet");
        Assert.Equal(0, report.Created);
    }

    [Fact]
    public async Task Headers_match_despite_arabic_spelling_variants()
    {
        var (db, _, svc, _) = await CreateAsync();
        var ms = Workbook(ws =>
        {
            // yeh instead of alef-maksura, extra spaces, alef variants
            var headers = new[] { "الكود", "اسم  الموظف", "الفرع", "تاريخ التعيين", "الراتب التامينى", "الراتب الأساسي" };
            for (var i = 0; i < headers.Length; i++) ws.Cell(1, i + 1).Value = headers[i];
            ws.Cell(2, 1).Value = "1"; ws.Cell(2, 2).Value = "x"; ws.Cell(2, 3).Value = "فرع الكوربة";
            ws.Cell(2, 4).Value = new DateTime(2020, 1, 1); ws.Cell(2, 5).Value = 100; ws.Cell(2, 6).Value = 700;
        });
        var report = await svc.ImportAsync(ms, Real());

        Assert.Equal(1, report.Created);
        Assert.Equal(1, report.ComponentValues);
        Assert.Equal(700m, (await db.EmployeeComponents.SingleAsync()).Amount);
    }

    // Runs against the real workbook when it is present on this machine (silently passes otherwise).
    [Fact]
    public async Task Real_payroll_setup_workbook_imports_all_twelve_employees()
    {
        if (!File.Exists(RealFile)) return;
        var (db, _, svc, _) = await CreateAsync();

        await using var fs = new FileStream(RealFile, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        var report = await svc.ImportAsync(fs, new ImportOptionsDto
        {
            EffectiveFrom = new DateTime(2026, 11, 1), DryRun = false, IncludeCompanyShare = true
        });

        var errors = report.Messages.Where(m => m.IsError).Select(m => $"row {m.Row}: {m.Key} [{m.Arg}]").ToList();
        Assert.True(errors.Count == 0, "Import errors: " + string.Join(" | ", errors));
        Assert.Equal(12, report.Created);
        Assert.Equal(0, report.Skipped);

        var e = await db.Employees.SingleAsync(x => x.Code == "13103");
        Assert.Equal(16700m, e.InsuredSalary);
        Assert.Equal(2005, e.HireDate.Year);

        var comps = await db.EmployeeComponents.Include(c => c.Component).Where(c => c.Employee.Code == "13103").ToListAsync();
        decimal Amount(string code) => comps.Single(c => c.Component.Code == code).Amount;
        Assert.Equal(2000m, Amount("basic_salary"));
        Assert.Equal(2291.66m, Amount("company_borne_tax"));
        Assert.Equal(100m, Amount("takaful_fund"));
        Assert.Equal(650m, Amount("medical_ins"));
        Assert.Equal(2291.66m, Amount("income_tax"));

        Assert.Equal(12, report.ShareRows);
        var share = await db.EmployeeCompanyShares.Include(s => s.Employee).SingleAsync(s => s.Employee.Code == "40049");
        Assert.Equal(1762.5m, share.SocialInsShare);
        Assert.Equal(926m, share.MedicalInsShare);
    }
}
