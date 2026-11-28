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
/// Imports the monthly variables sheet ("متغيرات الشهر"): one row per employee and month, one column per
/// monthly component. Only rows of the selected month are imported; rows of other months are counted and skipped,
/// so a workbook that holds several months can never overwrite the wrong one.
/// </summary>
public class MonthlyInputImportService : IMonthlyInputImportService
{
    private const string CodeHeader = "الكود";
    private const string MonthHeader = "الشهر";

    private readonly IUnitOfWork _uow;
    private readonly IAuditService _audit;

    public MonthlyInputImportService(IUnitOfWork uow, IAuditService audit)
    {
        _uow = uow;
        _audit = audit;
    }

    public async Task<MonthlyImportReportDto> ImportAsync(Stream file, int periodId, MonthlyImportOptionsDto options)
    {
        var report = new MonthlyImportReportDto { DryRun = options.DryRun };

        var period = await _uow.Periods.GetByIdAsync(periodId);
        if (period == null)
        {
            report.Messages.Add(new ImportMessageDto { IsError = true, Key = "Err_NotFound" });
            return report;
        }
        if (period.Status is not (PeriodStatus.Open or PeriodStatus.Calculated))
        {
            report.Messages.Add(new ImportMessageDto { IsError = true, Key = "Imp_PeriodClosed" });
            return report;
        }

        XLWorkbook wb;
        try { wb = new XLWorkbook(file); }
        catch
        {
            report.FileUnreadable = true;
            return report;
        }

        using (wb)
        {
            // Monthly components, matched by their Arabic or English name
            var components = (await _uow.Repository<PayComponent>().FindAsync(c => c.IsActive && c.Source == ComponentSource.Monthly));
            var byHeader = new Dictionary<string, PayComponent>();
            foreach (var c in components)
            {
                byHeader[NameHelper.Normalize(c.NameAr)] = c;
                byHeader[NameHelper.Normalize(c.NameEn)] = c;
            }

            var codeKey = NameHelper.Normalize(CodeHeader);
            var monthKey = NameHelper.Normalize(MonthHeader);
            var sheet = FindSheet(wb, map => map.ContainsKey(codeKey) && map.Keys.Any(byHeader.ContainsKey), out var headers);
            if (sheet == null)
            {
                report.Messages.Add(new ImportMessageDto { IsError = true, Key = "Imp_NoMonthlySheet" });
                return report;
            }

            var componentColumns = new List<(int Col, PayComponent Component, string Header)>();
            foreach (var (header, col) in headers)
            {
                if (header == codeKey || header == monthKey) continue;
                if (byHeader.TryGetValue(header, out var comp)) componentColumns.Add((col, comp, sheet.Cell(1, col).GetString().Trim()));
            }
            var hasMonthColumn = headers.ContainsKey(monthKey);

            var employees = (await _uow.Employees.GetAllAsync()).ToDictionary(e => e.Code);
            var repo = _uow.Repository<MonthlyInput>();
            var existing = (await repo.FindAsync(i => i.PeriodId == periodId)).ToDictionary(i => (i.EmployeeId, i.ComponentId));
            var seen = new HashSet<string>();
            var lastRow = sheet.LastRowUsed()?.RowNumber() ?? 1;

            for (var r = 2; r <= lastRow; r++)
            {
                if (sheet.Row(r).IsEmpty()) continue;
                report.RowsRead++;

                var errors = new List<ImportMessageDto>();
                void Err(string key, string? arg = null) => errors.Add(new ImportMessageDto { Row = r, IsError = true, Key = key, Arg = arg });

                // Month: rows of other months are skipped on purpose; a blank month means "this period".
                if (hasMonthColumn)
                {
                    var monthCell = sheet.Cell(r, headers[monthKey]);
                    if (!monthCell.IsEmpty())
                    {
                        var month = ReadDate(monthCell);
                        if (month == null) { Err("Imp_MonthInvalid"); }
                        else if (month.Value.Year != period.Year || month.Value.Month != period.Month)
                        {
                            report.RowsOtherMonth++;
                            continue;
                        }
                    }
                }

                var code = ReadCode(sheet.Cell(r, headers[codeKey]));
                Employee? emp = null;
                if (string.IsNullOrEmpty(code)) Err("Imp_CodeMissing");
                else if (!seen.Add(code)) Err("Imp_DuplicateInFile", code);
                else if (!employees.TryGetValue(code, out emp)) Err("Imp_EmployeeUnknown", code);
                else if (!emp.IsActive) Err("Imp_EmployeeInactive", code);

                var values = new List<(PayComponent Comp, decimal Amount)>();
                var warnings = new List<ImportMessageDto>();
                foreach (var (col, comp, header) in componentColumns)
                {
                    var amount = ReadDecimal(sheet.Cell(r, col), out var bad);
                    if (bad) { Err("Imp_AmountInvalid", header); continue; }
                    if (amount == null) continue;

                    // The old sheet writes deductions as negatives; the system stores positive amounts and uses the kind.
                    var wrongSign = (comp.Kind == ComponentKind.Earning && amount < 0) || (comp.Kind == ComponentKind.Deduction && amount > 0);
                    if (wrongSign) warnings.Add(new ImportMessageDto { Row = r, Key = "Imp_SignWarning", Arg = header });
                    values.Add((comp, Math.Round(Math.Abs(amount.Value), 2)));
                }

                if (errors.Count > 0)
                {
                    report.Messages.AddRange(errors);
                    report.RowsSkipped++;
                    continue;
                }
                report.Messages.AddRange(warnings);
                report.RowsImported++;

                foreach (var (comp, amount) in values)
                {
                    existing.TryGetValue((emp!.Id, comp.Id), out var row);
                    if (amount == 0)
                    {
                        // An explicit zero means "no entry": it clears an existing value (when overwriting is on).
                        if (row == null) continue;
                        if (!options.OverwriteExisting) { report.EntriesUnchanged++; continue; }
                        repo.Remove(row);
                        existing.Remove((emp.Id, comp.Id));
                        report.EntriesRemoved++;
                    }
                    else if (row == null)
                    {
                        var created = new MonthlyInput { PeriodId = periodId, EmployeeId = emp.Id, ComponentId = comp.Id, Amount = amount };
                        await repo.AddAsync(created);
                        existing[(emp.Id, comp.Id)] = created;
                        report.EntriesAdded++;
                    }
                    else if (row.Amount == amount) report.EntriesUnchanged++;
                    else if (!options.OverwriteExisting)
                    {
                        report.Messages.Add(new ImportMessageDto { Row = r, Key = "Imp_ValueKept", Arg = $"{comp.NameAr} ({row.Amount:0.##})" });
                        report.EntriesUnchanged++;
                    }
                    else
                    {
                        row.Amount = amount;
                        repo.Update(row);
                        report.EntriesUpdated++;
                    }
                }
            }

            if (options.DryRun) return report;   // nothing is saved on a dry run

            var changes = report.EntriesAdded + report.EntriesUpdated + report.EntriesRemoved;
            if (changes > 0 && period.Status == PeriodStatus.Calculated)
            {
                // Same rule as the grid: changed inputs make the calculated payslips stale.
                period.Status = PeriodStatus.Open;
                period.CalculatedAt = null;
                _uow.Periods.Update(period);
            }

            await _uow.CommitAsync();    // one transaction for the whole file
            await _audit.LogAsync("Import", "PayrollPeriod", periodId.ToString(), newValues: new
            {
                period.Year, period.Month, report.RowsImported, report.RowsSkipped, report.RowsOtherMonth,
                report.EntriesAdded, report.EntriesUpdated, report.EntriesRemoved
            });
            return report;
        }
    }
}
