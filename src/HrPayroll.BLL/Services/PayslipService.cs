using HrPayroll.BLL.Common;
using HrPayroll.BLL.Dtos;
using HrPayroll.BLL.Services.Interfaces;
using HrPayroll.DAL.Entities;
using HrPayroll.DAL.Enums;
using HrPayroll.DAL.Repositories.Interfaces;

namespace HrPayroll.BLL.Services;

public class PayslipService : IPayslipService
{
    private readonly IUnitOfWork _uow;
    private readonly IEmployeeService _employees;

    public PayslipService(IUnitOfWork uow, IEmployeeService employees)
    {
        _uow = uow;
        _employees = employees;
    }

    public async Task<MyPayDto?> GetMyOverviewAsync(string userId)
    {
        var emp = await _uow.Employees.GetByUserIdAsync(userId);
        if (emp == null) return null;

        var details = await _employees.GetDetailsAsync(emp.Id);   // current fixed pay, as of today
        var history = await _uow.Payslips.GetPublishedForEmployeeAsync(emp.Id);

        return new MyPayDto
        {
            EmployeeCode = emp.Code,
            Name = NameHelper.Pick(emp.NameAr, emp.NameEn),
            BranchName = NameHelper.Pick(emp.Branch.NameAr, emp.Branch.NameEn),
            HireDate = emp.HireDate, InsuredSalary = emp.InsuredSalary, IsActive = emp.IsActive,
            CurrentPay = details?.Components.Where(c => c.Amount > 0).ToList() ?? new List<ComponentValueDto>(),
            History = history.Select(p => new PayslipSummaryDto
            {
                PeriodId = p.PeriodId, Year = p.Period.Year, Month = p.Period.Month,
                Gross = p.Gross, TotalDeductions = p.TotalDeductions, Net = p.Net
            }).ToList()
        };
    }

    public async Task<PayslipDetailDto?> GetMyPayslipAsync(string userId, int periodId)
    {
        var emp = await _uow.Employees.GetByUserIdAsync(userId);
        if (emp == null) return null;

        // Looked up by (this employee, this month): another employee's payslip can never be returned, whatever the caller sends.
        var slip = await _uow.Payslips.GetForEmployeeAndPeriodAsync(emp.Id, periodId);
        if (slip == null || slip.Period.Status is not (PeriodStatus.Approved or PeriodStatus.Locked)) return null;

        return ToDetail(slip, emp.HireDate, includeWarnings: false);
    }

    public async Task<PayslipDetailDto?> GetPayslipAsync(int payslipId)
    {
        var slip = await _uow.Payslips.GetWithLinesAsync(payslipId);
        if (slip == null) return null;
        var emp = await _uow.Employees.GetByIdAsync(slip.EmployeeId);
        return ToDetail(slip, emp?.HireDate, includeWarnings: true);
    }

    private static PayslipDetailDto ToDetail(Payslip slip, DateTime? hireDate, bool includeWarnings)
    {
        PayslipLineDto Map(PayslipLine l) => new() { Name = NameHelper.Pick(l.NameAr, l.NameEn), Amount = l.Amount };
        var lines = slip.Lines.OrderBy(l => l.DisplayOrder).ToList();

        return new PayslipDetailDto
        {
            PayslipId = slip.Id, PeriodId = slip.PeriodId, Year = slip.Period.Year, Month = slip.Period.Month,
            PeriodStatus = slip.Period.Status,
            EmployeeCode = slip.EmployeeCode, EmployeeName = NameHelper.Pick(slip.EmployeeNameAr, slip.EmployeeNameEn),
            BranchName = NameHelper.Pick(slip.BranchNameAr, slip.BranchNameEn),
            HireDate = hireDate, InsuredSalary = slip.InsuredSalary,
            Earnings = lines.Where(l => l.Kind == ComponentKind.Earning).Select(Map).ToList(),
            Deductions = lines.Where(l => l.Kind == ComponentKind.Deduction).Select(Map).ToList(),
            Gross = slip.Gross, TotalDeductions = slip.TotalDeductions, Net = slip.Net,
            Warnings = includeWarnings && !string.IsNullOrEmpty(slip.Warnings)
                ? slip.Warnings.Split(';', StringSplitOptions.RemoveEmptyEntries).ToList()
                : new List<string>()
        };
    }
}
