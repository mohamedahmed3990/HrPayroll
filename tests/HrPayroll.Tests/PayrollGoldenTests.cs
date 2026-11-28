using ClosedXML.Excel;
using HrPayroll.BLL.Dtos;
using HrPayroll.BLL.Services;
using HrPayroll.DAL.Data;
using HrPayroll.DAL.Repositories;
using HrPayroll.DAL.Seed;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace HrPayroll.Tests;

/// <summary>
/// The exit criterion of Phase 6: the engine must give the same numbers as the Excel payroll sheet.
/// The workbook's own formulas are evaluated (ClosedXML) and compared, employee by employee, with the engine.
/// Runs only when the workbook is on this machine (silently passes otherwise).
/// </summary>
public class PayrollGoldenTests
{
    private const string RealFile = @"G:\Payroll_Setup.xlsx claude.xlsx";

    // Column numbers in the sheet "مسير الرواتب" (row 3 holds the headers, employees start at row 4)
    private const int ColCode = 1, ColGross = 13, ColInsurance = 25, ColTotalDeductions = 27, ColNet = 28;

    private static FileStream Open() => new(RealFile, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);

    [Fact]
    public async Task Engine_matches_the_excel_payroll_sheet_for_all_twelve_employees()
    {
        if (!File.Exists(RealFile)) return;

        // 1. Load the same data the sheet uses and run the engine
        var db = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        await DbSeeder.SeedBranchesAsync(db);
        await DbSeeder.SeedComponentsAsync(db);
        var uow = new UnitOfWork(db);
        var audit = new TestAudit();

        await using (var fs = Open())
            await new EmployeeImportService(uow, audit).ImportAsync(fs, new ImportOptionsDto { EffectiveFrom = new DateTime(2026, 11, 1), DryRun = false });
        var monthly = new MonthlyInputService(uow, audit);
        var periodId = (await monthly.OpenPeriodAsync(2026, 11)).Value;
        await using (var fs = Open())
            await new MonthlyInputImportService(uow, audit).ImportAsync(fs, periodId, new MonthlyImportOptionsDto { DryRun = false });

        var payroll = new PayrollService(uow, audit);
        var calc = await payroll.CalculateAsync(periodId);
        Assert.True(calc.Succeeded, string.Join(",", calc.Errors));
        Assert.Equal(12, calc.Value!.EmployeesCalculated);
        var ours = (await db.Payslips.ToListAsync()).ToDictionary(p => p.EmployeeCode);

        // 2. Evaluate the Excel formulas for the same month
        using var wb = new XLWorkbook(RealFile);
        var sheet = wb.Worksheets.Single(w => w.Name == "مسير الرواتب");
        var monthCell = sheet.Cell("B1").Value;   // a real date or a serial number, depending on how the cell is formatted
        var sheetMonth = monthCell.IsDateTime ? monthCell.GetDateTime() : DateTime.FromOADate(monthCell.GetNumber());
        Assert.Equal(new DateTime(2026, 11, 1), sheetMonth);   // the sheet is set to the same month as the engine run

        var compared = 0;
        var report = new List<string>();
        for (var r = 4; r <= 15; r++)
        {
            var code = sheet.Cell(r, ColCode).Value.ToString().Trim();
            Assert.True(ours.TryGetValue(code, out var p), $"Excel row {r} has code '{code}' that the engine did not produce");

            var excelGross = sheet.Cell(r, ColGross).Value.GetNumber();
            var excelInsurance = -sheet.Cell(r, ColInsurance).Value.GetNumber();          // the sheet shows deductions as negatives
            var excelDeductions = -sheet.Cell(r, ColTotalDeductions).Value.GetNumber();
            var excelNet = sheet.Cell(r, ColNet).Value.GetNumber();

            // guard against a formula that silently evaluated to zero
            Assert.True(excelGross > 0, $"Excel gross for {code} evaluated to {excelGross}");
            Assert.True(excelDeductions > 0, $"Excel deductions for {code} evaluated to {excelDeductions}");

            var insurance = await db.PayslipLines.Where(l => l.PayslipId == p!.Id && l.ComponentCode == "social_ins_emp").Select(l => l.Amount).SingleAsync();
            report.Add($"{code}: gross {p!.Gross} vs {excelGross}, deductions {p.TotalDeductions} vs {excelDeductions}, net {p.Net} vs {excelNet}");

            Assert.Equal((double)p.Gross, excelGross, 2);
            Assert.Equal((double)insurance, excelInsurance, 2);
            Assert.Equal((double)p.TotalDeductions, excelDeductions, 2);
            Assert.Equal((double)p.Net, excelNet, 2);
            compared++;
        }

        Assert.Equal(12, compared);
        // visible in the test log when run with -v n
        Console.WriteLine(string.Join(Environment.NewLine, report));
    }

    [Fact]
    public async Task Hand_checked_figures_for_two_employees()
    {
        if (!File.Exists(RealFile)) return;

        var db = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        await DbSeeder.SeedBranchesAsync(db);
        await DbSeeder.SeedComponentsAsync(db);
        var uow = new UnitOfWork(db);
        var audit = new TestAudit();
        await using (var fs = Open())
            await new EmployeeImportService(uow, audit).ImportAsync(fs, new ImportOptionsDto { EffectiveFrom = new DateTime(2026, 11, 1), DryRun = false });
        var periodId = (await new MonthlyInputService(uow, audit).OpenPeriodAsync(2026, 11)).Value;
        await using (var fs = Open())
            await new MonthlyInputImportService(uow, audit).ImportAsync(fs, periodId, new MonthlyImportOptionsDto { DryRun = false });
        await new PayrollService(uow, audit).CalculateAsync(periodId);

        // 13103: basic 2000 + company-borne 2291.66 = 4291.66.
        //        deductions 24 buffet + 100 takaful + 305.34 phone + 1358.98 premium + 650 medical + 2291.66 tax + 2000 loan + 1837 insurance = 8566.98
        var a = await db.Payslips.SingleAsync(p => p.EmployeeCode == "13103");
        Assert.Equal(4291.66m, a.Gross);
        Assert.Equal(8566.98m, a.TotalDeductions);
        Assert.Equal(-4275.32m, a.Net);
        Assert.Contains("NegativeNet", a.Warnings);

        // 40062: basic 4000 + company-borne 2291.66 + phone allowance 550 = 6841.66.
        //        deductions 584 buffet + 100 takaful + 200 hajj + 650 medical + 2291.66 tax + 33170 loan + 1837 insurance + 2000 family = 40832.66
        var b = await db.Payslips.SingleAsync(p => p.EmployeeCode == "40062");
        Assert.Equal(6841.66m, b.Gross);
        Assert.Equal(40832.66m, b.TotalDeductions);
        Assert.Equal(-33991.00m, b.Net);
    }
}
