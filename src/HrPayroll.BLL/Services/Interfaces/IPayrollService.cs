using HrPayroll.BLL.Common;
using HrPayroll.BLL.Dtos;

namespace HrPayroll.BLL.Services.Interfaces;

/// <summary>
/// The payroll run. Status flow: Open -> Calculated -> Approved -> Locked.
/// Calculated payslips are snapshots; approving freezes them for employees to see; locking makes them final.
/// </summary>
public interface IPayrollService
{
    Task<List<PayrollPeriodListItemDto>> GetPeriodsAsync();
    /// <param name="includeCompanyContributions">Company contribution columns (employer cost) are shown only to users allowed to see the company share.</param>
    Task<PayrollSheetDto?> GetSheetAsync(int periodId, int? branchId, string? search, bool includeCompanyContributions = false);

    /// <summary>Open or Calculated months only. Recalculating updates the payslips in place.</summary>
    Task<OperationResult<CalculationResultDto>> CalculateAsync(int periodId);
    /// <summary>Calculated -> Approved. Refused when the data changed since the calculation.</summary>
    Task<OperationResult> ApproveAsync(int periodId);
    /// <summary>Approved -> Calculated, so the numbers can be corrected. A reason is required and logged.</summary>
    Task<OperationResult> UnapproveAsync(int periodId, string reason);
    /// <summary>Approved -> Locked.</summary>
    Task<OperationResult> LockAsync(int periodId);
    /// <summary>Locked -> Approved. A reason is required and logged.</summary>
    Task<OperationResult> UnlockAsync(int periodId, string reason);

    /// <summary>The payroll sheet as an Excel file laid out like the old "مسير الرواتب" sheet.</summary>
    Task<byte[]?> BuildSheetExcelAsync(int periodId, int? branchId, bool includeCompanyContributions = false);
}
