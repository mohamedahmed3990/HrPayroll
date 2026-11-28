using HrPayroll.BLL.Dtos;
using HrPayroll.BLL.Services.Interfaces;
using HrPayroll.DAL.Entities;
using HrPayroll.DAL.Enums;
using HrPayroll.DAL.Repositories.Interfaces;

namespace HrPayroll.BLL.Services;

public class DashboardService : IDashboardService
{
    private readonly IUnitOfWork _uow;

    public DashboardService(IUnitOfWork uow) => _uow = uow;

    public async Task<DashboardDto> GetAsync(bool includeEmployees, bool includePayroll)
    {
        var dto = new DashboardDto();

        if (includeEmployees)
        {
            dto.ActiveEmployees = (await _uow.Employees.FindAsync(e => e.IsActive)).Count;
            dto.Branches = (await _uow.Repository<Branch>().FindAsync(b => b.IsActive)).Count;
        }
        if (!includePayroll) return dto;

        var periods = await _uow.Periods.GetAllDescendingAsync();
        var slips = (await _uow.Repository<Payslip>().GetAllAsync()).GroupBy(s => s.PeriodId).ToDictionary(g => g.Key, g => g.ToList());

        // newest month that has payslips, whatever its status
        var latest = periods.FirstOrDefault(p => slips.ContainsKey(p.Id));
        if (latest != null)
        {
            var s = slips[latest.Id];
            dto.Latest = new PayrollKpiDto
            {
                PeriodId = latest.Id, Year = latest.Year, Month = latest.Month, Status = latest.Status, Employees = s.Count,
                Gross = s.Sum(x => x.Gross), Deductions = s.Sum(x => x.TotalDeductions), Net = s.Sum(x => x.Net),
                WarningCount = s.Count(x => !string.IsNullOrEmpty(x.Warnings)), NegativeNetCount = s.Count(x => x.Net < 0)
            };
        }

        dto.Trend = periods.Where(p => slips.ContainsKey(p.Id)).Take(6).OrderBy(p => p.Year).ThenBy(p => p.Month)
            .Select(p => new TrendPointDto { Year = p.Year, Month = p.Month, Gross = slips[p.Id].Sum(x => x.Gross), Net = slips[p.Id].Sum(x => x.Net) })
            .ToList();

        var inputs = (await _uow.Repository<MonthlyInput>().GetAllAsync()).GroupBy(i => i.PeriodId).ToDictionary(g => g.Key, g => g.Count());
        dto.Pending = periods.Where(p => p.Status is PeriodStatus.Open or PeriodStatus.Calculated)
            .Select(p => new PendingPeriodDto { PeriodId = p.Id, Year = p.Year, Month = p.Month, Status = p.Status, InputEntries = inputs.GetValueOrDefault(p.Id) })
            .ToList();
        return dto;
    }
}
