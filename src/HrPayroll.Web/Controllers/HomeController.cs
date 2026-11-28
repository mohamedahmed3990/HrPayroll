using System.Diagnostics;
using System.Security.Claims;
using HrPayroll.BLL.Services.Interfaces;
using HrPayroll.DAL.Constants;
using HrPayroll.Web.Models;
using HrPayroll.Web.ViewModels;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace HrPayroll.Web.Controllers;

[Authorize]
public class HomeController : Controller
{
    private readonly IPayslipService _payslips;
    private readonly IDashboardService _dashboard;
    private readonly IPermissionService _permissions;

    public HomeController(IPayslipService payslips, IDashboardService dashboard, IPermissionService permissions)
    {
        _payslips = payslips;
        _dashboard = dashboard;
        _permissions = permissions;
    }

    public async Task<IActionResult> Index()
    {
        var vm = new HomeViewModel
        {
            ShowEmployees = await _permissions.HasPermissionAsync(User, Permissions.EmployeesView),
            ShowPayroll = await _permissions.HasPermissionAsync(User, Permissions.PayrollView),
            CanOpenMonthly = await _permissions.HasPermissionAsync(User, Permissions.MonthlyInputsView),
            CanOpenPayroll = await _permissions.HasPermissionAsync(User, Permissions.PayrollView)
        };

        // Employees get their latest payslip on the dashboard. Only when the role may see own payslips at all.
        if (await _permissions.HasPermissionAsync(User, Permissions.MyPayslipsView))
        {
            vm.My = await _payslips.GetMyOverviewAsync(User.FindFirstValue(ClaimTypes.NameIdentifier)!);
            vm.ShowMyPay = true;
        }

        // Staff figures: only what the user's permissions allow is even queried
        if (vm.ShowEmployees || vm.ShowPayroll)
            vm.Dashboard = await _dashboard.GetAsync(includeEmployees: vm.ShowEmployees, includePayroll: vm.ShowPayroll);
        return View(vm);
    }

    [AllowAnonymous]
    [ResponseCache(Duration = 0, Location = ResponseCacheLocation.None, NoStore = true)]
    public IActionResult Error(int? code = null) =>
        View(new ErrorViewModel { RequestId = Activity.Current?.Id ?? HttpContext.TraceIdentifier, StatusCode = code });
}
