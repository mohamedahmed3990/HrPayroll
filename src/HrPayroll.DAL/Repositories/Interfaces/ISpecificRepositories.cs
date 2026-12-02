using HrPayroll.DAL.Common;
using HrPayroll.DAL.Entities;

namespace HrPayroll.DAL.Repositories.Interfaces;

public interface IEmployeeRepository : IGenericRepository<Employee>
{
    /// <summary>Paged list with search (code or name) and optional branch / active filters.</summary>
    Task<PagedResult<Employee>> GetPagedAsync(string? search, int? branchId, bool? isActive, int page, int pageSize);
    Task<Employee?> GetByCodeAsync(string code);
    Task<Employee?> GetByUserIdAsync(string userId);
    /// <summary>Employee with Branch and fixed components (and each component definition).</summary>
    Task<Employee?> GetWithComponentsAsync(int id);
    Task<bool> CodeExistsAsync(string code, int? excludeId = null);
    /// <summary>
    /// True when another (not deleted) employee already has this account number. Spaces, dashes and letter case are
    /// ignored, so "EG38 0019-0005" and "eg3800190005" are the same account.
    /// </summary>
    Task<bool> AccountNumberExistsAsync(string accountNumber, int? excludeId = null);
    Task<string> GenerateNextCodeAsync();
    /// <summary>Active employees, used when building a payroll period.</summary>
    Task<List<Employee>> GetActiveWithComponentsAsync();
    /// <summary>Unpaged search (code or name) with the branch loaded, ordered by code.</summary>
    Task<List<Employee>> SearchAsync(string? search, bool? isActive);
}

public interface IPayrollPeriodRepository : IGenericRepository<PayrollPeriod>
{
    Task<PayrollPeriod?> GetByYearMonthAsync(int year, int month);
    Task<PayrollPeriod?> GetLatestAsync();
    /// <summary>All periods, newest first.</summary>
    Task<List<PayrollPeriod>> GetAllDescendingAsync();
}

public interface IPayslipRepository : IGenericRepository<Payslip>
{
    /// <summary>All payslips of a period with their lines, optionally for one branch.</summary>
    Task<List<Payslip>> GetByPeriodAsync(int periodId, int? branchId = null);
    Task<Payslip?> GetWithLinesAsync(int payslipId);
    Task<Payslip?> GetForEmployeeAndPeriodAsync(int employeeId, int periodId);
    /// <summary>One employee payslips, newest period first. Only periods that are approved or locked.</summary>
    Task<List<Payslip>> GetPublishedForEmployeeAsync(int employeeId);
    Task<bool> AnyForPeriodAsync(int periodId);
    /// <summary>Removes all payslips (and lines) of a period before it is recalculated.</summary>
    Task DeleteByPeriodAsync(int periodId);
    /// <summary>Payslips of a period with their lines, tracked so a recalculation can update them in place.</summary>
    Task<List<Payslip>> GetTrackedByPeriodAsync(int periodId);
    /// <summary>Physically removes a payslip snapshot (and its lines). Snapshots are rebuilt, not kept as history.</summary>
    void HardDelete(Payslip payslip);
    void HardDeleteLines(IEnumerable<PayslipLine> lines);
}

public interface IPayComponentRepository : IGenericRepository<PayComponent>
{
    /// <summary>All components in display order (tracked, so callers can change DisplayOrder).</summary>
    Task<List<PayComponent>> GetOrderedAsync();
    /// <summary>How many employee values, monthly inputs and payslip lines refer to each component.</summary>
    Task<Dictionary<int, int>> GetUsageCountsAsync();
    Task<bool> IsInUseAsync(int componentId);
}

public interface IAuditLogRepository : IGenericRepository<AuditLog>
{
    /// <summary>Newest first. Read-only (no tracking).</summary>
    Task<PagedResult<AuditLog>> GetPagedAsync(AuditFilter filter);
    Task<List<string>> GetActionsAsync();
    Task<List<string>> GetEntitiesAsync();
}
