using HrPayroll.BLL.Common;
using HrPayroll.BLL.Services.Interfaces;
using HrPayroll.DAL.Constants;
using HrPayroll.Web.Authorization;
using HrPayroll.Web.ViewModels;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Rendering;
using Microsoft.Extensions.Localization;

namespace HrPayroll.Web.Controllers;

/// <summary>The payroll run: calculate a month, review the sheet, approve, lock.</summary>
public class PayrollController : Controller
{
    private readonly IPayrollService _payroll;
    private readonly IBranchService _branches;
    private readonly IPermissionService _permissions;
    private readonly IPayslipService _payslips;
    private readonly IStringLocalizer<SharedResource> _t;

    public PayrollController(IPayrollService payroll, IBranchService branches, IPermissionService permissions,
        IPayslipService payslips, IStringLocalizer<SharedResource> t)
    {
        _payroll = payroll;
        _branches = branches;
        _permissions = permissions;
        _payslips = payslips;
        _t = t;
    }

    /// <summary>Any employee's payslip, for payroll staff (Payroll.View). Shows the review warnings too.</summary>
    [HttpGet, HasPermission(Permissions.PayrollView)]
    public async Task<IActionResult> Payslip(int id)
    {
        var slip = await _payslips.GetPayslipAsync(id);
        return slip == null ? NotFound() : View(slip);
    }

    [HttpGet, HasPermission(Permissions.PayrollView)]
    public async Task<IActionResult> Index() =>
        View(new PayrollIndexViewModel { Periods = await _payroll.GetPeriodsAsync() });

    [HttpGet, HasPermission(Permissions.PayrollView)]
    public async Task<IActionResult> Sheet(int id, int? branchId, string? search)
    {
        var companyShare = await _permissions.HasPermissionAsync(User, Permissions.CompanyShareView);
        var sheet = await _payroll.GetSheetAsync(id, branchId, search, companyShare);
        if (sheet == null) return NotFound();

        return View(new PayrollSheetViewModel
        {
            Sheet = sheet, BranchId = branchId, Search = search,
            BranchOptions = (await _branches.GetOptionsAsync(branchId)).Select(b => new SelectListItem(b.Text, b.Id.ToString(), b.Id == branchId)).ToList(),
            CanCalculate = await _permissions.HasPermissionAsync(User, Permissions.PayrollCalculate),
            CanApprove = await _permissions.HasPermissionAsync(User, Permissions.PayrollApprove),
            CanLock = await _permissions.HasPermissionAsync(User, Permissions.PayrollLock),
            CanUnlock = await _permissions.HasPermissionAsync(User, Permissions.PayrollUnlock),
            CanEditInputs = await _permissions.HasPermissionAsync(User, Permissions.MonthlyInputsView)
        });
    }

    [HttpGet, HasPermission(Permissions.PayrollView)]
    public async Task<IActionResult> Export(int id, int? branchId)
    {
        var sheet = await _payroll.GetSheetAsync(id, null, null);
        var companyShare = await _permissions.HasPermissionAsync(User, Permissions.CompanyShareView);
        var bytes = sheet == null ? null : await _payroll.BuildSheetExcelAsync(id, branchId, companyShare);
        if (sheet == null || bytes == null) return NotFound();
        return File(bytes, "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet",
            $"Payroll_{sheet.Period.Year}-{sheet.Period.Month:00}.xlsx");
    }

    // ---------- workflow (all post/redirect/get back to the sheet) ----------

    [HttpPost, HasPermission(Permissions.PayrollCalculate)]
    public async Task<IActionResult> Calculate(int id)
    {
        var result = await _payroll.CalculateAsync(id);
        if (!result.Succeeded) return Failed(id, result);

        var r = result.Value!;
        var message = _t["CalcDone", r.EmployeesCalculated, r.WarningCount].Value;
        if (r.NotYetHired > 0) message += " " + _t["CalcNotYetHired", r.NotYetHired].Value;
        TempData["Success"] = message;
        return RedirectToAction(nameof(Sheet), new { id });
    }

    [HttpPost, HasPermission(Permissions.PayrollApprove)]
    public async Task<IActionResult> Approve(int id) => Done(id, await _payroll.ApproveAsync(id));

    [HttpPost, HasPermission(Permissions.PayrollApprove)]
    public async Task<IActionResult> Unapprove(int id, string? reason) => Done(id, await _payroll.UnapproveAsync(id, reason ?? ""));

    [HttpPost, HasPermission(Permissions.PayrollLock)]
    public async Task<IActionResult> Lock(int id) => Done(id, await _payroll.LockAsync(id));

    [HttpPost, HasPermission(Permissions.PayrollUnlock)]
    public async Task<IActionResult> Unlock(int id, string? reason) => Done(id, await _payroll.UnlockAsync(id, reason ?? ""));

    private IActionResult Done(int id, OperationResult result)
    {
        if (!result.Succeeded) return Failed(id, result);
        TempData["Success"] = _t["Saved"].Value;
        return RedirectToAction(nameof(Sheet), new { id });
    }

    private IActionResult Failed(int id, OperationResult result)
    {
        TempData["Error"] = string.Join(" ", result.Errors.Select(e => _t[e].Value));
        return RedirectToAction(nameof(Sheet), new { id });
    }
}
