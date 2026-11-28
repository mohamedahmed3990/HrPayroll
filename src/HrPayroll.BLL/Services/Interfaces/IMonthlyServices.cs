using HrPayroll.BLL.Common;
using HrPayroll.BLL.Dtos;

namespace HrPayroll.BLL.Services.Interfaces;

public interface IMonthlyInputService
{
    Task<List<PeriodListItemDto>> GetPeriodsAsync();
    Task<PeriodDto?> GetPeriodAsync(int periodId);
    /// <summary>Returns the period for the month, creating it (Open) when it does not exist yet.</summary>
    Task<OperationResult<int>> OpenPeriodAsync(int year, int month);
    Task<MonthlyGridDto?> GetGridAsync(int periodId, int? branchId, string? search);
    /// <summary>
    /// Applies the posted cells. Only the cells in the list are touched, so a filtered grid never wipes the
    /// rows that were not displayed. Returns how many entries were added, changed or removed.
    /// </summary>
    Task<OperationResult<int>> SaveGridAsync(int periodId, IEnumerable<GridCellDto> cells);
    /// <summary>An Excel file in the same layout the importer reads (deductions written as negatives, like the old sheet).</summary>
    Task<byte[]?> BuildTemplateAsync(int periodId);
}

public interface IMonthlyInputImportService
{
    Task<MonthlyImportReportDto> ImportAsync(Stream file, int periodId, MonthlyImportOptionsDto options);
}
