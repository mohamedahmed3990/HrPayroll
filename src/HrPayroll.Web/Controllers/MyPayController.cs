using System.Security.Claims;
using HrPayroll.BLL.Services.Interfaces;
using HrPayroll.DAL.Constants;
using HrPayroll.Web.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace HrPayroll.Web.Controllers;

/// <summary>
/// Employee self-service. Everything here is read-only and scoped to the logged-in user: the employee is found
/// from the account link, so there is no employee id in any URL or form field that could be changed.
/// </summary>
[HasPermission(Permissions.MyPayslipsView)]
public class MyPayController : Controller
{
    private readonly IPayslipService _payslips;
    public MyPayController(IPayslipService payslips) => _payslips = payslips;

    private string UserId => User.FindFirstValue(ClaimTypes.NameIdentifier)!;

    [HttpGet]
    public async Task<IActionResult> Index()
    {
        var my = await _payslips.GetMyOverviewAsync(UserId);
        return my == null ? View("NotLinked") : View(my);
    }

    /// <summary>The id is a payroll MONTH (period), not a payslip: the payslip is always the caller's own for that month.</summary>
    [HttpGet]
    public async Task<IActionResult> Payslip(int id)
    {
        var slip = await _payslips.GetMyPayslipAsync(UserId, id);
        return slip == null ? NotFound() : View(slip);   // same 404 for "not yours", "not published" and "does not exist"
    }
}
