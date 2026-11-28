using ClosedXML.Excel;
using HrPayroll.BLL.Common;
using HrPayroll.BLL.Dtos;
using HrPayroll.BLL.Payroll;
using HrPayroll.BLL.Services.Interfaces;
using HrPayroll.DAL.Abstractions;
using HrPayroll.DAL.Entities;
using HrPayroll.DAL.Enums;
using HrPayroll.DAL.Repositories.Interfaces;

namespace HrPayroll.BLL.Services;

public class PayrollService : IPayrollService
{
    private readonly IUnitOfWork _uow;
    private readonly IAuditService _audit;
    private readonly ICurrentUser? _current;
    private readonly PayrollCalculator _calculator = new();

    public PayrollService(IUnitOfWork uow, IAuditService audit, ICurrentUser? current = null)
    {
        _uow = uow;
        _audit = audit;
        _current = current;
    }

    // =====================================================================================
    // Queries
    // =====================================================================================

    public async Task<List<PayrollPeriodListItemDto>> GetPeriodsAsync()
    {
        var periods = await _uow.Periods.GetAllDescendingAsync();
        var slips = (await _uow.Repository<Payslip>().GetAllAsync()).GroupBy(p => p.PeriodId).ToDictionary(g => g.Key);

        return periods.Select(p =>
        {
            var g = slips.GetValueOrDefault(p.Id);
            return new PayrollPeriodListItemDto
            {
                Id = p.Id, Year = p.Year, Month = p.Month, Status = p.Status,
                PayslipCount = g?.Count() ?? 0,
                TotalGross = g?.Sum(s => s.Gross) ?? 0m,
                TotalDeductions = g?.Sum(s => s.TotalDeductions) ?? 0m,
                TotalNet = g?.Sum(s => s.Net) ?? 0m,
                WarningCount = g?.Count(s => !string.IsNullOrEmpty(s.Warnings)) ?? 0
            };
        }).ToList();
    }

    public async Task<PayrollSheetDto?> GetSheetAsync(int periodId, int? branchId, string? search, bool includeCompanyContributions = false)
    {
        var period = await _uow.Periods.GetByIdAsync(periodId);
        if (period == null) return null;

        var slips = await _uow.Payslips.GetByPeriodAsync(periodId, branchId);
        if (!string.IsNullOrWhiteSpace(search))
        {
            var s = search.Trim();
            slips = slips.Where(p => p.EmployeeCode.Contains(s, StringComparison.OrdinalIgnoreCase)
                                     || p.EmployeeNameAr.Contains(s) || (p.EmployeeNameEn?.Contains(s, StringComparison.OrdinalIgnoreCase) ?? false)).ToList();
        }

        // Columns: every component that has a value for someone this month, in configured order.
        bool Visible(PayslipLine l) => includeCompanyContributions || l.Kind != ComponentKind.CompanyContribution;
        var columns = slips.SelectMany(p => p.Lines).Where(Visible)
            .GroupBy(l => l.ComponentCode)
            .Select(g => new { Line = g.OrderBy(l => l.DisplayOrder).First(), Order = g.Min(l => l.DisplayOrder) })
            .OrderBy(x => x.Order)
            .Select(x => new SheetColumnDto
            {
                Code = x.Line.ComponentCode, Name = NameHelper.Pick(x.Line.NameAr, x.Line.NameEn), NameAr = x.Line.NameAr,
                Kind = x.Line.Kind, DisplayOrder = x.Order
            }).ToList();

        var rows = slips.Select(p => new SheetRowDto
        {
            PayslipId = p.Id, EmployeeId = p.EmployeeId, Code = p.EmployeeCode,
            Name = NameHelper.Pick(p.EmployeeNameAr, p.EmployeeNameEn), NameAr = p.EmployeeNameAr,
            BranchName = NameHelper.Pick(p.BranchNameAr, p.BranchNameEn), BranchNameAr = p.BranchNameAr,
            InsuredSalary = p.InsuredSalary,
            Amounts = p.Lines.Where(Visible).ToDictionary(l => l.ComponentCode, l => l.Amount),
            Gross = p.Gross, TotalDeductions = p.TotalDeductions, Net = p.Net,
            Warnings = SplitWarnings(p.Warnings)
        }).ToList();

        var stale = period.Status switch
        {
            PeriodStatus.Open => rows.Count > 0,                                 // inputs changed after a calculation
            PeriodStatus.Calculated => await IsStaleAsync(period),
            _ => false                                                           // approved and locked snapshots are final
        };

        return new PayrollSheetDto
        {
            Period = ToInfo(period), Columns = columns, Rows = rows,
            ColumnTotals = columns.ToDictionary(c => c.Code, c => rows.Sum(r => r.Amounts.GetValueOrDefault(c.Code))),
            TotalGross = rows.Sum(r => r.Gross), TotalDeductions = rows.Sum(r => r.TotalDeductions), TotalNet = rows.Sum(r => r.Net),
            WarningCount = rows.Count(r => r.Warnings.Count > 0), IsStale = stale
        };
    }

    // =====================================================================================
    // Calculation
    // =====================================================================================

    private record Computed(List<(Employee Employee, PayslipCalc Calc)> Results, int NotYetHired);

    /// <summary>Runs the calculator for every employee who is on the payroll in the period. Saves nothing.</summary>
    private async Task<Computed> ComputeAsync(PayrollPeriod period)
    {
        var refDate = PayrollRules.ReferenceDate(period.Year, period.Month);

        var defs = (await _uow.Components.GetOrderedAsync()).Where(c => c.IsActive)
            .Select(c => new ComponentDef(c.Id, c.Code, c.NameAr, c.NameEn, c.Kind, c.Source, c.CalcType, c.Rate, c.DisplayOrder))
            .ToList();
        var fixedDefs = defs.Where(d => d.Source == ComponentSource.Fixed).ToList();

        var employees = await _uow.Employees.GetActiveWithComponentsAsync();
        var eligible = employees.Where(e => e.HireDate.Date <= refDate).ToList();   // not hired yet => no payslip

        var inputs = (await _uow.Repository<MonthlyInput>().FindAsync(i => i.PeriodId == period.Id))
                     .GroupBy(i => i.EmployeeId).ToDictionary(g => g.Key, g => g.ToList());

        var results = new List<(Employee, PayslipCalc)>();
        foreach (var emp in eligible)
        {
            var fixedAmounts = new Dictionary<int, decimal>();
            foreach (var def in fixedDefs)
            {
                var current = ComponentHistory.InEffect(emp.Components.Where(c => c.ComponentId == def.Id), refDate);
                if (current != null) fixedAmounts[def.Id] = current.Amount;
            }

            var monthly = (inputs.GetValueOrDefault(emp.Id) ?? new List<MonthlyInput>())
                          .ToDictionary(i => i.ComponentId, i => i.Amount);

            results.Add((emp, _calculator.Calculate(new EmployeeInput
            {
                Id = emp.Id, InsuredSalary = emp.InsuredSalary, FixedAmounts = fixedAmounts, MonthlyAmounts = monthly
            }, defs)));
        }
        return new Computed(results, employees.Count - eligible.Count);
    }

    public async Task<OperationResult<CalculationResultDto>> CalculateAsync(int periodId)
    {
        var period = await _uow.Periods.GetByIdAsync(periodId);
        if (period == null) return OperationResult<CalculationResultDto>.Fail("Err_NotFound");
        if (period.Status is not (PeriodStatus.Open or PeriodStatus.Calculated))
            return OperationResult<CalculationResultDto>.Fail("Err_InvalidTransition");

        var computed = await ComputeAsync(period);
        if (computed.Results.Count == 0) return OperationResult<CalculationResultDto>.Fail("Err_NoEmployees");

        var branches = (await _uow.Repository<Branch>().GetAllAsync()).ToDictionary(b => b.Id);
        var existing = (await _uow.Payslips.GetTrackedByPeriodAsync(periodId)).ToDictionary(p => p.EmployeeId);

        // Update the payslips in place (so their ids stay stable); add new ones; remove those that no longer apply.
        foreach (var (emp, calc) in computed.Results)
        {
            var isNew = !existing.Remove(emp.Id, out var slip);
            slip ??= new Payslip { PeriodId = periodId, EmployeeId = emp.Id };

            var branch = branches.GetValueOrDefault(emp.BranchId);
            slip.EmployeeCode = emp.Code;
            slip.EmployeeNameAr = emp.NameAr;
            slip.EmployeeNameEn = emp.NameEn;
            slip.BranchNameAr = branch?.NameAr ?? string.Empty;
            slip.BranchNameEn = branch?.NameEn;
            slip.InsuredSalary = emp.InsuredSalary;
            slip.Gross = calc.Gross;
            slip.TotalDeductions = calc.TotalDeductions;
            slip.Net = calc.Net;
            slip.Warnings = calc.Warnings.Count == 0 ? null : string.Join(';', calc.Warnings);

            if (!isNew)
            {
                _uow.Payslips.HardDeleteLines(slip.Lines.ToList());
                slip.Lines.Clear();
            }
            foreach (var line in calc.Lines)
            {
                slip.Lines.Add(new PayslipLine
                {
                    ComponentId = line.Component.Id, ComponentCode = line.Component.Code,
                    NameAr = line.Component.NameAr, NameEn = line.Component.NameEn,
                    Kind = line.Component.Kind, Amount = line.Amount, DisplayOrder = line.Component.DisplayOrder
                });
            }
            if (isNew) await _uow.Payslips.AddAsync(slip);
        }
        foreach (var leftover in existing.Values) _uow.Payslips.HardDelete(leftover);

        period.Status = PeriodStatus.Calculated;
        period.CalculatedAt = DateTime.UtcNow;
        _uow.Periods.Update(period);
        await _uow.CommitAsync();

        var result = new CalculationResultDto
        {
            EmployeesCalculated = computed.Results.Count, NotYetHired = computed.NotYetHired,
            WarningCount = computed.Results.Count(r => r.Calc.Warnings.Count > 0),
            NegativeNetCount = computed.Results.Count(r => r.Calc.Net < 0)
        };
        await _audit.LogAsync("Calculate", "PayrollPeriod", periodId.ToString(), newValues: new
        {
            period.Year, period.Month, result.EmployeesCalculated, result.NotYetHired, result.WarningCount, result.NegativeNetCount,
            TotalNet = computed.Results.Sum(r => r.Calc.Net)
        });
        return OperationResult<CalculationResultDto>.Ok(result);
    }

    /// <summary>
    /// True when the saved payslips of a calculated month no longer match what the current data would give
    /// (an employee's pay was edited, a component changed, someone was added...). Compared per employee and per component.
    /// </summary>
    private async Task<bool> IsStaleAsync(PayrollPeriod period)
    {
        var computed = await ComputeAsync(period);
        var saved = (await _uow.Payslips.GetByPeriodAsync(period.Id)).ToDictionary(p => p.EmployeeId);

        if (computed.Results.Count != saved.Count) return true;
        foreach (var (emp, calc) in computed.Results)
        {
            if (!saved.TryGetValue(emp.Id, out var slip)) return true;
            if (slip.Gross != calc.Gross || slip.TotalDeductions != calc.TotalDeductions || slip.Net != calc.Net) return true;

            var a = slip.Lines.ToDictionary(l => l.ComponentCode, l => l.Amount);
            var b = calc.Lines.ToDictionary(l => l.Component.Code, l => l.Amount);
            if (a.Count != b.Count || a.Any(kv => !b.TryGetValue(kv.Key, out var v) || v != kv.Value)) return true;
        }
        return false;
    }

    // =====================================================================================
    // Workflow
    // =====================================================================================

    public async Task<OperationResult> ApproveAsync(int periodId)
    {
        var period = await _uow.Periods.GetByIdAsync(periodId);
        if (period == null) return OperationResult.Fail("Err_NotFound");
        if (period.Status != PeriodStatus.Calculated) return OperationResult.Fail("Err_InvalidTransition");

        // Never approve numbers that no longer match the data (for example pay edited after the calculation).
        if (await IsStaleAsync(period)) return OperationResult.Fail("Err_PayrollStale");

        period.Status = PeriodStatus.Approved;
        period.ApprovedBy = _current?.UserName;
        period.ApprovedAt = DateTime.UtcNow;
        _uow.Periods.Update(period);
        await _uow.CommitAsync();
        await _audit.LogAsync("Approve", "PayrollPeriod", periodId.ToString(), newValues: new { period.Year, period.Month });
        return OperationResult.Ok();
    }

    public async Task<OperationResult> UnapproveAsync(int periodId, string reason) =>
        await TransitionAsync(periodId, "Unapprove", PeriodStatus.Approved, PeriodStatus.Calculated, reason, requireReason: true);

    public async Task<OperationResult> LockAsync(int periodId) =>
        await TransitionAsync(periodId, "Lock", PeriodStatus.Approved, PeriodStatus.Locked, null, requireReason: false);

    public async Task<OperationResult> UnlockAsync(int periodId, string reason) =>
        await TransitionAsync(periodId, "Unlock", PeriodStatus.Locked, PeriodStatus.Approved, reason, requireReason: true);

    private async Task<OperationResult> TransitionAsync(int periodId, string action, PeriodStatus from, PeriodStatus to,
        string? reason, bool requireReason)
    {
        var period = await _uow.Periods.GetByIdAsync(periodId);
        if (period == null) return OperationResult.Fail("Err_NotFound");
        if (period.Status != from) return OperationResult.Fail("Err_InvalidTransition");
        reason = reason?.Trim();
        if (requireReason && string.IsNullOrEmpty(reason)) return OperationResult.Fail("Err_ReasonRequired");

        period.Status = to;
        switch (to)
        {
            case PeriodStatus.Locked:
                period.LockedBy = _current?.UserName;
                period.LockedAt = DateTime.UtcNow;
                break;
            case PeriodStatus.Approved:      // unlocked: the lock is gone, the approval stands
                period.LockedBy = null;
                period.LockedAt = null;
                break;
            case PeriodStatus.Calculated:    // unapproved: back to the calculated state
                period.ApprovedBy = null;
                period.ApprovedAt = null;
                break;
        }
        _uow.Periods.Update(period);
        await _uow.CommitAsync();
        await _audit.LogAsync(action, "PayrollPeriod", periodId.ToString(),
            oldValues: new { Status = from.ToString() }, newValues: new { period.Year, period.Month, Status = to.ToString(), Reason = reason });
        return OperationResult.Ok();
    }

    // =====================================================================================
    // Excel export (same layout as the old sheet)
    // =====================================================================================

    public async Task<byte[]?> BuildSheetExcelAsync(int periodId, int? branchId, bool includeCompanyContributions = false)
    {
        var sheet = await GetSheetAsync(periodId, branchId, null, includeCompanyContributions);
        if (sheet == null) return null;

        var earnings = sheet.Columns.Where(c => c.Kind == ComponentKind.Earning).ToList();
        var deductions = sheet.Columns.Where(c => c.Kind == ComponentKind.Deduction).ToList();
        var company = sheet.Columns.Where(c => c.Kind == ComponentKind.CompanyContribution).ToList();

        using var wb = new XLWorkbook();
        var ws = wb.AddWorksheet("مسير الرواتب");
        ws.RightToLeft = true;

        ws.Cell(1, 1).Value = "شهر المسير";
        ws.Cell(1, 2).Value = new DateTime(sheet.Period.Year, sheet.Period.Month, 1);
        ws.Cell(1, 2).Style.DateFormat.Format = "yyyy-mm";
        ws.Range(1, 1, 1, 2).Style.Font.Bold = true;

        // Columns in the old order: employee data, earnings, gross, deductions, total deductions, net
        var headers = new List<(string Title, Func<SheetRowDto, XLCellValue> Value, bool Money)>
        {
            ("الكود", r => r.Code, false), ("اسم الموظف", r => r.NameAr, false),
            ("الفرع", r => r.BranchNameAr, false), ("الراتب التأميني", r => r.InsuredSalary, true)
        };
        headers.AddRange(earnings.Select(c => (c.NameAr, (Func<SheetRowDto, XLCellValue>)(r => r.Amounts.GetValueOrDefault(c.Code)), true)));
        headers.Add(("اجمالي المستحق", r => r.Gross, true));
        // Like the old sheet, deductions are written as negative numbers
        headers.AddRange(deductions.Select(c => (c.NameAr, (Func<SheetRowDto, XLCellValue>)(r => -r.Amounts.GetValueOrDefault(c.Code)), true)));
        headers.Add(("اجمالي الخصومات", r => -r.TotalDeductions, true));
        headers.Add(("الإجمالى", r => r.Net, true));
        // Company contributions (employer cost) come after net: they are not part of the employee's pay
        headers.AddRange(company.Select(c => (c.NameAr, (Func<SheetRowDto, XLCellValue>)(r => r.Amounts.GetValueOrDefault(c.Code)), true)));

        const int headerRow = 3;
        for (var i = 0; i < headers.Count; i++)
        {
            var cell = ws.Cell(headerRow, i + 1);
            cell.Value = headers[i].Title;
            cell.Style.Font.Bold = true;
            cell.Style.Fill.BackgroundColor = XLColor.FromHtml("#E9EEF4");
            cell.Style.Alignment.WrapText = true;
        }

        var row = headerRow + 1;
        foreach (var r in sheet.Rows)
        {
            for (var i = 0; i < headers.Count; i++)
            {
                var cell = ws.Cell(row, i + 1);
                if (i == 0) cell.Style.NumberFormat.Format = "@";
                cell.Value = headers[i].Value(r);
                if (headers[i].Money) cell.Style.NumberFormat.Format = "#,##0.00;[Red]-#,##0.00";
            }
            row++;
        }

        // Totals row
        ws.Cell(row, 2).Value = "الإجمالى";
        for (var i = 4; i < headers.Count; i++)
        {
            ws.Cell(row, i + 1).Value = Enumerable.Range(0, sheet.Rows.Count).Sum(k => ws.Cell(headerRow + 1 + k, i + 1).GetDouble());
            ws.Cell(row, i + 1).Style.NumberFormat.Format = "#,##0.00;[Red]-#,##0.00";
        }
        ws.Row(row).Style.Font.Bold = true;
        ws.Row(row).Style.Border.TopBorder = XLBorderStyleValues.Thin;

        ws.SheetView.FreezeRows(headerRow);
        ws.SheetView.FreezeColumns(2);
        ws.Columns().AdjustToContents();

        using var ms = new MemoryStream();
        wb.SaveAs(ms);
        return ms.ToArray();
    }

    // ---------- helpers ----------

    private static List<string> SplitWarnings(string? warnings) =>
        string.IsNullOrEmpty(warnings) ? new List<string>() : warnings.Split(';', StringSplitOptions.RemoveEmptyEntries).ToList();

    private static PayrollPeriodInfoDto ToInfo(PayrollPeriod p) => new()
    {
        Id = p.Id, Year = p.Year, Month = p.Month, Status = p.Status, CalculatedAt = p.CalculatedAt,
        ApprovedBy = p.ApprovedBy, ApprovedAt = p.ApprovedAt, LockedBy = p.LockedBy, LockedAt = p.LockedAt
    };
}
