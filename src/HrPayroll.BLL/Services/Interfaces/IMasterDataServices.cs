using HrPayroll.BLL.Common;
using HrPayroll.BLL.Dtos;
using HrPayroll.DAL.Common;

namespace HrPayroll.BLL.Services.Interfaces;

public interface IBranchService
{
    Task<List<BranchDto>> GetAllAsync();
    Task<BranchFormDto?> GetForEditAsync(int id);
    /// <summary>Active branches for dropdowns, plus the given one even if it is inactive.</summary>
    Task<List<OptionDto>> GetOptionsAsync(int? includeId = null);
    Task<OperationResult<int>> CreateAsync(BranchFormDto dto);
    Task<OperationResult> UpdateAsync(BranchFormDto dto);
    Task<OperationResult> DeleteAsync(int id);
}

public interface IEmployeeService
{
    Task<PagedResult<EmployeeListItemDto>> GetPagedAsync(EmployeeFilterDto filter);
    Task<EmployeeFormDto?> GetForEditAsync(int id);
    Task<EmployeeDetailsDto?> GetDetailsAsync(int id, DateTime? asOf = null);
    Task<OperationResult<int>> CreateAsync(EmployeeFormDto dto);
    /// <summary>The employee code is immutable: it is ignored on update.</summary>
    Task<OperationResult> UpdateAsync(EmployeeFormDto dto);
    Task<OperationResult> SetActiveAsync(int id, bool active);
    /// <summary>Soft-deletes an employee that has no payroll history.</summary>
    Task<OperationResult> DeleteAsync(int id);
    /// <summary>Saves new fixed-component values effective from a date; unchanged values are left alone.</summary>
    Task<OperationResult<int>> SaveComponentsAsync(int employeeId, DateTime effectiveFrom, Dictionary<int, decimal> amounts);
}

public interface ICompanyShareService
{
    Task<List<CompanyShareRowDto>> GetOverviewAsync(string? search);
    Task<CompanyShareEditDto?> GetForEditAsync(int employeeId);
    Task<OperationResult> SaveAsync(int employeeId, DateTime effectiveFrom, decimal social, decimal medical);
}

public interface IPayComponentService
{
    Task<List<PayComponentDto>> GetAllAsync();
    Task<PayComponentFormDto?> GetForEditAsync(int id);
    Task<OperationResult<int>> CreateAsync(PayComponentFormDto dto);
    Task<OperationResult> UpdateAsync(PayComponentFormDto dto);
    Task<OperationResult> SetActiveAsync(int id, bool active);
    /// <summary>Deletes a custom component that nothing refers to. System or used components are deactivated instead.</summary>
    Task<OperationResult> DeleteAsync(int id);
    /// <summary>Swaps the component with its neighbour of the same kind (earnings stay together, deductions stay together).</summary>
    Task<OperationResult> MoveAsync(int id, bool up);
}

public interface IEmployeeImportService
{
    Task<ImportReportDto> ImportAsync(Stream file, ImportOptionsDto options);
}
