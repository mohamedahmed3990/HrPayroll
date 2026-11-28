using HrPayroll.BLL.Dtos;

namespace HrPayroll.BLL.Services.Interfaces;

public interface IPayslipService
{
    /// <summary>
    /// The logged-in employee's own page: profile, current pay structure and published payslips.
    /// The employee is found from the account link (Employee.UserId); there is no employee id parameter to tamper with.
    /// Returns null when the account is not linked to an employee.
    /// </summary>
    Task<MyPayDto?> GetMyOverviewAsync(string userId);

    /// <summary>
    /// The logged-in employee's payslip for a month. Null when there is none, when the month is not approved yet,
    /// or when the account has no employee: the caller cannot tell these apart.
    /// </summary>
    Task<PayslipDetailDto?> GetMyPayslipAsync(string userId, int periodId);

    /// <summary>Any payslip, for HR and payroll staff (the caller must hold Payroll.View). Includes the review warnings.</summary>
    Task<PayslipDetailDto?> GetPayslipAsync(int payslipId);
}
