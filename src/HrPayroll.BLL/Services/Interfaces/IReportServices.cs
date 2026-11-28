using HrPayroll.BLL.Dtos;
using HrPayroll.DAL.Common;

namespace HrPayroll.BLL.Services.Interfaces;

/// <summary>
/// Management reports built from the saved payslips (the same numbers employees and the payroll sheet show).
/// The caller decides who may see which report; CompanyCost must only be offered to holders of CompanyShare.View.
/// </summary>
public interface IReportService
{
    /// <summary>Months that have payslips, newest first.</summary>
    Task<List<ReportPeriodOption>> GetPeriodOptionsAsync();
    Task<ReportDto?> BranchSummaryAsync(int periodId);
    /// <param name="includeCompanyContributions">Adds the company contributions section (needs CompanyShare.View).</param>
    Task<ReportDto?> ComponentSummaryAsync(int periodId, bool includeCompanyContributions = false);
    Task<ReportDto> MonthlyTrendAsync(int year);
    /// <summary>Gross pay plus the company contributions (Pay components), per branch and per employee.</summary>
    Task<ReportDto?> CompanyCostAsync(int periodId);
    /// <summary>Years that have at least one payslip, newest first.</summary>
    Task<List<int>> GetYearsAsync();
}

public interface IDashboardService
{
    /// <param name="includeEmployees">Fill the headcount (the caller holds Employees.View).</param>
    /// <param name="includePayroll">Fill the payroll figures (the caller holds Payroll.View).</param>
    Task<DashboardDto> GetAsync(bool includeEmployees, bool includePayroll);
}

public interface IAuditQueryService
{
    Task<PagedResult<AuditRowDto>> GetPagedAsync(AuditQueryDto query);
    Task<List<string>> GetActionsAsync();
    Task<List<string>> GetEntitiesAsync();
}
