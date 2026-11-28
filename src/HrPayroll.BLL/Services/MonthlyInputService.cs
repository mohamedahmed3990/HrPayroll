using ClosedXML.Excel;
using HrPayroll.BLL.Common;
using HrPayroll.BLL.Dtos;
using HrPayroll.BLL.Services.Interfaces;
using HrPayroll.DAL.Entities;
using HrPayroll.DAL.Enums;
using HrPayroll.DAL.Repositories.Interfaces;

namespace HrPayroll.BLL.Services;

/// <summary>Periods and the monthly variables (commissions, buffet, loans...) entered for each employee.</summary>
public class MonthlyInputService : IMonthlyInputService
{
    private readonly IUnitOfWork _uow;
    private readonly IAuditService _audit;

    public MonthlyInputService(IUnitOfWork uow, IAuditService audit)
    {
        _uow = uow;
        _audit = audit;
    }

    // ---------- periods ----------

    public async Task<List<PeriodListItemDto>> GetPeriodsAsync()
    {
        var periods = await _uow.Periods.GetAllDescendingAsync();
        var inputs = (await _uow.Repository<MonthlyInput>().GetAllAsync()).GroupBy(i => i.PeriodId)
                     .ToDictionary(g => g.Key, g => (Entries: g.Count(), Employees: g.Select(i => i.EmployeeId).Distinct().Count()));

        return periods.Select(p => new PeriodListItemDto
        {
            Id = p.Id, Year = p.Year, Month = p.Month, Status = p.Status,
            EntryCount = inputs.GetValueOrDefault(p.Id).Entries, EmployeeCount = inputs.GetValueOrDefault(p.Id).Employees
        }).ToList();
    }

    public async Task<PeriodDto?> GetPeriodAsync(int periodId)
    {
        var p = await _uow.Periods.GetByIdAsync(periodId);
        return p == null ? null : new PeriodDto { Id = p.Id, Year = p.Year, Month = p.Month, Status = p.Status };
    }

    public async Task<OperationResult<int>> OpenPeriodAsync(int year, int month)
    {
        if (year < 2000 || year > 2100 || month < 1 || month > 12) return OperationResult<int>.Fail("Err_PeriodInvalid");

        var existing = await _uow.Periods.GetByYearMonthAsync(year, month);
        if (existing != null) return OperationResult<int>.Ok(existing.Id);

        var period = new PayrollPeriod { Year = year, Month = month, Status = PeriodStatus.Open };
        await _uow.Periods.AddAsync(period);
        await _uow.CommitAsync();
        await _audit.LogAsync("Create", "PayrollPeriod", period.Id.ToString(), newValues: new { year, month });
        return OperationResult<int>.Ok(period.Id);
    }

    // ---------- grid ----------

    public async Task<MonthlyGridDto?> GetGridAsync(int periodId, int? branchId, string? search)
    {
        var period = await GetPeriodAsync(periodId);
        if (period == null) return null;

        var columns = await GetColumnsAsync();
        var employees = (await _uow.Employees.SearchAsync(search, isActive: true))
                        .Where(e => branchId == null || e.BranchId == branchId).ToList();
        var inputs = (await _uow.Repository<MonthlyInput>().FindAsync(i => i.PeriodId == periodId))
                     .GroupBy(i => i.EmployeeId).ToDictionary(g => g.Key, g => g.ToList());

        var rows = employees.Select(e => new GridRowDto
        {
            EmployeeId = e.Id, Code = e.Code, Name = NameHelper.Pick(e.NameAr, e.NameEn),
            BranchName = NameHelper.Pick(e.Branch.NameAr, e.Branch.NameEn),
            Amounts = (inputs.GetValueOrDefault(e.Id) ?? new List<MonthlyInput>()).ToDictionary(i => i.ComponentId, i => i.Amount)
        }).ToList();

        var totals = columns.ToDictionary(c => c.ComponentId, c => rows.Sum(r => r.Amounts.GetValueOrDefault(c.ComponentId)));
        return new MonthlyGridDto { Period = period, Columns = columns, Rows = rows, Totals = totals };
    }

    public async Task<OperationResult<int>> SaveGridAsync(int periodId, IEnumerable<GridCellDto> cells)
    {
        var period = await _uow.Periods.GetByIdAsync(periodId);
        if (period == null) return OperationResult<int>.Fail("Err_NotFound");
        if (period.Status is not (PeriodStatus.Open or PeriodStatus.Calculated)) return OperationResult<int>.Fail("Err_PeriodClosed");

        var components = (await _uow.Repository<PayComponent>().FindAsync(c => c.IsActive && c.Source == ComponentSource.Monthly))
                         .ToDictionary(c => c.Id);
        var employees = (await _uow.Employees.FindAsync(e => e.IsActive)).ToDictionary(e => e.Id);

        // Validate everything first so a bad cell never leaves the grid half saved. The last value for a cell wins.
        var wanted = new Dictionary<(int Emp, int Comp), decimal>();
        foreach (var cell in cells)
        {
            if (!components.ContainsKey(cell.ComponentId)) return OperationResult<int>.Fail("Err_ComponentInvalid");
            if (!employees.ContainsKey(cell.EmployeeId)) return OperationResult<int>.Fail("Err_NotFound");
            if (cell.Amount < 0) return OperationResult<int>.Fail("Err_NegativeAmount");
            wanted[(cell.EmployeeId, cell.ComponentId)] = Math.Round(cell.Amount, 2);
        }

        var repo = _uow.Repository<MonthlyInput>();
        var existing = (await repo.FindAsync(i => i.PeriodId == periodId)).ToDictionary(i => (i.EmployeeId, i.ComponentId));
        int added = 0, updated = 0, removed = 0;

        foreach (var ((emp, comp), amount) in wanted)
        {
            existing.TryGetValue((emp, comp), out var row);
            if (amount == 0)
            {
                if (row == null) continue;
                repo.Remove(row);     // soft delete; the unique key is free again
                removed++;
            }
            else if (row == null)
            {
                await repo.AddAsync(new MonthlyInput { PeriodId = periodId, EmployeeId = emp, ComponentId = comp, Amount = amount });
                added++;
            }
            else if (row.Amount != amount)
            {
                row.Amount = amount;
                repo.Update(row);
                updated++;
            }
        }

        var changes = added + updated + removed;
        if (changes == 0) return OperationResult<int>.Ok(0);

        // Payslips of a calculated month are now stale: the month goes back to Open and must be calculated again.
        if (period.Status == PeriodStatus.Calculated)
        {
            period.Status = PeriodStatus.Open;
            period.CalculatedAt = null;
            _uow.Periods.Update(period);
        }

        await _uow.CommitAsync();
        await _audit.LogAsync("UpdateInputs", "PayrollPeriod", periodId.ToString(),
            newValues: new { period.Year, period.Month, added, updated, removed });
        return OperationResult<int>.Ok(changes);
    }

    // ---------- Excel template ----------

    public async Task<byte[]?> BuildTemplateAsync(int periodId)
    {
        var period = await _uow.Periods.GetByIdAsync(periodId);
        if (period == null) return null;

        var columns = await GetColumnsAsync(arabic: true);
        var employees = await _uow.Employees.SearchAsync(null, isActive: true);
        var inputs = (await _uow.Repository<MonthlyInput>().FindAsync(i => i.PeriodId == periodId))
                     .ToDictionary(i => (i.EmployeeId, i.ComponentId), i => i.Amount);

        using var wb = new XLWorkbook();
        var ws = wb.AddWorksheet("متغيرات الشهر");
        ws.RightToLeft = true;

        var headers = new List<string> { "الشهر", "الكود", "اسم الموظف" };
        headers.AddRange(columns.Select(c => c.Name));
        for (var i = 0; i < headers.Count; i++)
        {
            var cell = ws.Cell(1, i + 1);
            cell.Value = headers[i];
            cell.Style.Font.Bold = true;
            cell.Style.Fill.BackgroundColor = XLColor.FromHtml("#E9EEF4");
        }

        var month = new DateTime(period.Year, period.Month, 1);
        var r = 2;
        foreach (var e in employees)
        {
            ws.Cell(r, 1).Value = month;
            ws.Cell(r, 1).Style.DateFormat.Format = "yyyy-mm";
            ws.Cell(r, 2).Style.NumberFormat.Format = "@";
            ws.Cell(r, 2).Value = e.Code;
            ws.Cell(r, 3).Value = e.NameAr;

            for (var c = 0; c < columns.Count; c++)
            {
                if (!inputs.TryGetValue((e.Id, columns[c].ComponentId), out var amount)) continue;
                // Same convention as the old sheet: deductions are written as negative numbers.
                ws.Cell(r, 4 + c).Value = columns[c].Kind == ComponentKind.Deduction ? -amount : amount;
                ws.Cell(r, 4 + c).Style.NumberFormat.Format = "#,##0.00";
            }
            r++;
        }
        ws.SheetView.FreezeRows(1);
        ws.Columns().AdjustToContents();

        using var ms = new MemoryStream();
        wb.SaveAs(ms);
        return ms.ToArray();
    }

    // ---------- helpers ----------

    private async Task<List<GridColumnDto>> GetColumnsAsync(bool arabic = false)
    {
        var components = await _uow.Repository<PayComponent>().FindAsync(c => c.IsActive && c.Source == ComponentSource.Monthly);
        return components.OrderBy(c => c.DisplayOrder).Select(c => new GridColumnDto
        {
            ComponentId = c.Id, Code = c.Code, Kind = c.Kind,
            Name = arabic ? c.NameAr : NameHelper.Pick(c.NameAr, c.NameEn)
        }).ToList();
    }
}
