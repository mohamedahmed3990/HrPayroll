using System.Globalization;
using ClosedXML.Excel;
using HrPayroll.BLL.Common;
using HrPayroll.BLL.Dtos;
using HrPayroll.BLL.Services.Interfaces;
using HrPayroll.DAL.Entities;
using HrPayroll.DAL.Enums;
using HrPayroll.DAL.Repositories.Interfaces;
using static HrPayroll.BLL.Services.ExcelReader;

namespace HrPayroll.BLL.Services;

/// <summary>
/// Loads employees, their fixed pay components and (optionally) the company insurance share from the
/// existing Payroll_Setup workbook. Sheets and columns are found by their Arabic headers, not by position,
/// so a renamed or re-ordered sheet still imports. Rows with problems are skipped and reported.
/// </summary>
public class EmployeeImportService : IEmployeeImportService
{
    private static readonly string[] EmployeeHeaders = { "الكود", "اسم الموظف", "الفرع", "تاريخ التعيين", "الراتب التأميني" };
    private static readonly string[] ShareHeaders = { "الكود", "حصة الشركة تأمينات اجتماعية", "حصة الشركة التأمين الطبي" };

    private readonly IUnitOfWork _uow;
    private readonly IAuditService _audit;

    public EmployeeImportService(IUnitOfWork uow, IAuditService audit)
    {
        _uow = uow;
        _audit = audit;
    }

    public async Task<ImportReportDto> ImportAsync(Stream file, ImportOptionsDto options)
    {
        var report = new ImportReportDto { DryRun = options.DryRun };

        XLWorkbook wb;
        try { wb = new XLWorkbook(file); }
        catch
        {
            report.FileUnreadable = true;
            return report;
        }

        using (wb)
        {
            var sheet = FindSheet(wb, EmployeeHeaders, out var headers);
            if (sheet == null)
            {
                report.Messages.Add(new ImportMessageDto { IsError = true, Key = "Imp_NoSheet" });
                return report;
            }

            // Reference data
            var branches = new Dictionary<string, Branch>();
            foreach (var b in await _uow.Repository<Branch>().GetAllAsync())
            {
                branches[NameHelper.Normalize(b.NameAr)] = b;
                if (!string.IsNullOrWhiteSpace(b.NameEn)) branches[NameHelper.Normalize(b.NameEn)] = b;
            }

            var components = await _uow.Repository<PayComponent>().GetAllAsync();
            var fixedByHeader = new Dictionary<string, PayComponent>();
            foreach (var c in components.Where(c => c.IsActive && c.Source == ComponentSource.Fixed))
            {
                fixedByHeader[NameHelper.Normalize(c.NameAr)] = c;
                fixedByHeader[NameHelper.Normalize(c.NameEn)] = c;
            }
            var otherKnown = components.Where(c => !(c.IsActive && c.Source == ComponentSource.Fixed))
                                       .SelectMany(c => new[] { NameHelper.Normalize(c.NameAr), NameHelper.Normalize(c.NameEn) })
                                       .ToHashSet();

            // Which sheet columns are fixed components; anything else is reported once as a warning.
            var componentColumns = new List<(int Col, PayComponent Component, string Header)>();
            foreach (var (header, col) in headers)
            {
                if (EmployeeHeaders.Select(NameHelper.Normalize).Contains(header)) continue;
                if (fixedByHeader.TryGetValue(header, out var comp))
                    componentColumns.Add((col, comp, sheet.Cell(1, col).GetString().Trim()));
                else if (!otherKnown.Contains(header))
                    report.Messages.Add(new ImportMessageDto { Row = 1, Key = "Imp_UnknownColumn", Arg = sheet.Cell(1, col).GetString().Trim() });
            }

            var existingByCode = (await _uow.Employees.GetAllAsync()).ToDictionary(e => e.Code);
            var existingRows = (await _uow.Repository<EmployeeComponent>().GetAllAsync())
                               .GroupBy(r => (r.EmployeeId, r.ComponentId))
                               .ToDictionary(g => g.Key, g => g.ToList());
            var byCode = new Dictionary<string, Employee>(existingByCode);   // existing + created in this run
            var seen = new HashSet<string>();

            int Col(string h) => headers[NameHelper.Normalize(h)];
            var lastRow = sheet.LastRowUsed()?.RowNumber() ?? 1;

            for (var r = 2; r <= lastRow; r++)
            {
                if (sheet.Row(r).IsEmpty()) continue;
                var errors = new List<ImportMessageDto>();
                void Err(string key, string? arg = null) => errors.Add(new ImportMessageDto { Row = r, IsError = true, Key = key, Arg = arg });

                var code = ReadCode(sheet.Cell(r, Col("الكود")));
                if (string.IsNullOrEmpty(code)) { Err("Imp_CodeMissing"); }
                else if (!seen.Add(code)) { Err("Imp_DuplicateInFile", code); }

                var nameAr = sheet.Cell(r, Col("اسم الموظف")).GetString().Trim();
                if (string.IsNullOrEmpty(nameAr)) Err("Imp_NameMissing");

                var branchText = sheet.Cell(r, Col("الفرع")).GetString().Trim();
                branches.TryGetValue(NameHelper.Normalize(branchText), out var branch);
                if (branch == null) Err("Imp_BranchUnknown", branchText);

                var hire = ReadDate(sheet.Cell(r, Col("تاريخ التعيين")));
                if (hire == null || hire.Value.Year < 1950) Err("Imp_HireDateInvalid");

                var insured = ReadDecimal(sheet.Cell(r, Col("الراتب التأميني")), out var insuredBad);
                if (insured == null || insuredBad) Err("Imp_AmountInvalid", "الراتب التأميني");

                // Component values (blank cells are simply not set)
                var values = new List<(PayComponent Comp, decimal Amount)>();
                var warnings = new List<ImportMessageDto>();
                foreach (var (col, comp, header) in componentColumns)
                {
                    var amount = ReadDecimal(sheet.Cell(r, col), out var bad);
                    if (bad) { Err("Imp_AmountInvalid", header); continue; }
                    if (amount == null) continue;

                    // The workbook writes deductions as negatives; the system stores positive amounts and uses the kind.
                    var wrongSign = (comp.Kind == ComponentKind.Earning && amount < 0) || (comp.Kind == ComponentKind.Deduction && amount > 0);
                    if (wrongSign) warnings.Add(new ImportMessageDto { Row = r, Key = "Imp_SignWarning", Arg = header });
                    values.Add((comp, Math.Abs(amount.Value)));
                }

                if (errors.Count > 0)
                {
                    report.Messages.AddRange(errors);
                    report.Skipped++;
                    continue;
                }
                report.Messages.AddRange(warnings);

                // Create or update
                Employee emp;
                var isNew = !byCode.TryGetValue(code, out var found);
                if (isNew)
                {
                    emp = new Employee
                    {
                        Code = code, NameAr = nameAr, BranchId = branch!.Id, Branch = branch,
                        HireDate = hire!.Value.Date, InsuredSalary = Math.Round(insured!.Value, 2), IsActive = true
                    };
                    await _uow.Employees.AddAsync(emp);
                    byCode[code] = emp;
                    report.Created++;
                }
                else if (!options.UpdateExisting)
                {
                    report.Messages.Add(new ImportMessageDto { Row = r, Key = "Imp_ExistingSkipped", Arg = code });
                    report.Skipped++;
                    continue;
                }
                else
                {
                    emp = found!;
                    emp.NameAr = nameAr;
                    emp.BranchId = branch!.Id;
                    emp.Branch = branch;
                    emp.HireDate = hire!.Value.Date;
                    emp.InsuredSalary = Math.Round(insured!.Value, 2);
                    _uow.Employees.Update(emp);
                    report.Updated++;
                }

                foreach (var (comp, amount) in values)
                {
                    var key = (emp.Id, comp.Id);
                    var rows = isNew ? new List<EmployeeComponent>() : existingRows.GetValueOrDefault(key) ?? new List<EmployeeComponent>();
                    var (changed, added) = ComponentHistory.Apply(rows, options.EffectiveFrom, Math.Round(amount, 2));
                    if (!changed) continue;
                    report.ComponentValues++;
                    if (added != null)
                    {
                        added.Employee = emp;
                        added.ComponentId = comp.Id;
                        await _uow.Repository<EmployeeComponent>().AddAsync(added);
                    }
                }
            }

            if (options.IncludeCompanyShare) await ImportShareAsync(wb, options, byCode, report);

            if (options.DryRun) return report;      // nothing is saved on a dry run

            await _uow.CommitAsync();                // one transaction for the whole file
            await _audit.LogAsync("Import", "Employee", null, newValues: new
            {
                report.Created, report.Updated, report.Skipped, report.ComponentValues, report.ShareRows,
                EffectiveFrom = options.EffectiveFrom.ToString("yyyy-MM-dd")
            });
            return report;
        }
    }

    private async Task ImportShareAsync(XLWorkbook wb, ImportOptionsDto options, Dictionary<string, Employee> byCode, ImportReportDto report)
    {
        var sheet = FindSheet(wb, ShareHeaders, out var headers);
        if (sheet == null)
        {
            report.Messages.Add(new ImportMessageDto { Row = 0, Key = "Imp_ShareSheetMissing" });
            return;
        }

        var repo = _uow.Repository<EmployeeCompanyShare>();
        var date = options.EffectiveFrom.Date;
        var existing = (await repo.GetAllAsync()).ToDictionary(s => (s.EmployeeId, s.EffectiveFrom.Date));
        var lastRow = sheet.LastRowUsed()?.RowNumber() ?? 1;

        for (var r = 2; r <= lastRow; r++)
        {
            if (sheet.Row(r).IsEmpty()) continue;
            var code = ReadCode(sheet.Cell(r, headers[NameHelper.Normalize("الكود")]));
            if (string.IsNullOrEmpty(code))
            {
                // Totals rows and other lines without a code are not employees: note them, do not fail.
                report.Messages.Add(new ImportMessageDto { Row = r, Key = "Imp_ShareRowNoCode" });
                continue;
            }
            if (!byCode.TryGetValue(code, out var emp))
            {
                report.Messages.Add(new ImportMessageDto { Row = r, IsError = true, Key = "Imp_ShareEmployeeUnknown", Arg = code });
                continue;
            }

            var social = ReadDecimal(sheet.Cell(r, headers[NameHelper.Normalize("حصة الشركة تأمينات اجتماعية")]), out var b1) ?? 0m;
            var medical = ReadDecimal(sheet.Cell(r, headers[NameHelper.Normalize("حصة الشركة التأمين الطبي")]), out var b2) ?? 0m;
            if (b1 || b2) { report.Messages.Add(new ImportMessageDto { Row = r, IsError = true, Key = "Imp_AmountInvalid", Arg = code }); continue; }
            social = Math.Round(Math.Abs(social), 2);
            medical = Math.Round(Math.Abs(medical), 2);

            if (emp.Id != 0 && existing.TryGetValue((emp.Id, date), out var row))
            {
                if (row.SocialInsShare == social && row.MedicalInsShare == medical) continue;
                row.SocialInsShare = social;
                row.MedicalInsShare = medical;
                repo.Update(row);
            }
            else
            {
                await repo.AddAsync(new EmployeeCompanyShare { Employee = emp, EffectiveFrom = date, SocialInsShare = social, MedicalInsShare = medical });
            }
            report.ShareRows++;
        }
    }
}
