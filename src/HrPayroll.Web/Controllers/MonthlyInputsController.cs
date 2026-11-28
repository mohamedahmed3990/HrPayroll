using System.Globalization;
using HrPayroll.BLL.Dtos;
using HrPayroll.BLL.Services.Interfaces;
using HrPayroll.DAL.Constants;
using HrPayroll.Web.Authorization;
using HrPayroll.Web.ViewModels;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Rendering;
using Microsoft.Extensions.Localization;

namespace HrPayroll.Web.Controllers;

/// <summary>Monthly variables: commissions, buffet, loans and the other values entered every month.</summary>
public class MonthlyInputsController : Controller
{
    private const long MaxImportBytes = 10 * 1024 * 1024;

    private readonly IMonthlyInputService _monthly;
    private readonly IMonthlyInputImportService _import;
    private readonly IBranchService _branches;
    private readonly IPermissionService _permissions;
    private readonly IStringLocalizer<SharedResource> _t;

    public MonthlyInputsController(IMonthlyInputService monthly, IMonthlyInputImportService import, IBranchService branches,
        IPermissionService permissions,
        IStringLocalizer<SharedResource> t)
    {
        _monthly = monthly;
        _import = import;
        _branches = branches;
        _permissions = permissions;
        _t = t;
    }

    // ---------- months ----------

    [HasPermission(Permissions.MonthlyInputsView)]
    public async Task<IActionResult> Index()
    {
        var periods = await _monthly.GetPeriodsAsync();
        var next = periods.Count > 0 ? new DateTime(periods[0].Year, periods[0].Month, 1).AddMonths(1) : DateTime.Today;
        return View(new MonthlyIndexViewModel
        {
            Periods = periods, SuggestedYear = next.Year, SuggestedMonth = next.Month,
            CanEdit = await CanEditAsync()
        });
    }

    [HttpPost, HasPermission(Permissions.MonthlyInputsEdit)]
    public async Task<IActionResult> Open(int year, int month)
    {
        var result = await _monthly.OpenPeriodAsync(year, month);
        if (!result.Succeeded)
        {
            TempData["Error"] = string.Join(" ", result.Errors.Select(e => _t[e].Value));
            return RedirectToAction(nameof(Index));
        }
        return RedirectToAction(nameof(Grid), new { id = result.Value });
    }

    // ---------- grid ----------

    [HasPermission(Permissions.MonthlyInputsView)]
    public async Task<IActionResult> Grid(int id, int? branchId, string? search)
    {
        var grid = await _monthly.GetGridAsync(id, branchId, search);
        if (grid == null) return NotFound();

        return View(new MonthlyGridViewModel
        {
            Grid = grid, BranchId = branchId, Search = search, CanEdit = await CanEditAsync() && grid.Period.IsEditable,
            BranchOptions = (await _branches.GetOptionsAsync(branchId)).Select(b => new SelectListItem(b.Text, b.Id.ToString(), b.Id == branchId)).ToList()
        });
    }

    // Inputs are posted as name="cell_{employeeId}_{componentId}". A blank box means no entry (zero).
    [HttpPost, HasPermission(Permissions.MonthlyInputsEdit)]
    public async Task<IActionResult> SaveGrid(int id, int? branchId, string? search)
    {
        var cells = new List<GridCellDto>();
        foreach (var key in Request.Form.Keys.Where(k => k.StartsWith("cell_", StringComparison.Ordinal)))
        {
            var parts = key.Split('_');
            if (parts.Length != 3 || !int.TryParse(parts[1], out var emp) || !int.TryParse(parts[2], out var comp))
            {
                TempData["Error"] = _t["Err_AmountInvalid"].Value;
                return RedirectToAction(nameof(Grid), new { id, branchId, search });
            }

            var text = Request.Form[key].ToString().Trim();
            decimal amount = 0m;
            if (text.Length > 0 && !decimal.TryParse(text, NumberStyles.Number, CultureInfo.InvariantCulture, out amount))
            {
                TempData["Error"] = _t["Err_AmountInvalid"].Value;
                return RedirectToAction(nameof(Grid), new { id, branchId, search });
            }
            cells.Add(new GridCellDto { EmployeeId = emp, ComponentId = comp, Amount = amount });
        }

        var result = await _monthly.SaveGridAsync(id, cells);
        if (!result.Succeeded) TempData["Error"] = string.Join(" ", result.Errors.Select(e => _t[e].Value));
        else if (result.Value == 0) TempData["Success"] = _t["NoChanges"].Value;
        else TempData["Success"] = _t["ComponentsUpdated", result.Value].Value;
        return RedirectToAction(nameof(Grid), new { id, branchId, search });
    }

    // ---------- Excel ----------

    [HasPermission(Permissions.MonthlyInputsView)]
    public async Task<IActionResult> Template(int id)
    {
        var period = await _monthly.GetPeriodAsync(id);
        var bytes = period == null ? null : await _monthly.BuildTemplateAsync(id);
        if (period == null || bytes == null) return NotFound();
        return File(bytes, "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet",
            $"Monthly_{period.Year}-{period.Month:00}.xlsx");
    }

    [HttpGet, HasPermission(Permissions.MonthlyInputsEdit)]
    public async Task<IActionResult> Import(int id)
    {
        var period = await _monthly.GetPeriodAsync(id);
        return period == null ? NotFound() : View(new MonthlyImportViewModel { Period = period });
    }

    [HttpPost, HasPermission(Permissions.MonthlyInputsEdit)]
    [RequestSizeLimit(MaxImportBytes)]
    public async Task<IActionResult> Import(int id, MonthlyImportViewModel vm, IFormFile? file, string mode = "validate")
    {
        var period = await _monthly.GetPeriodAsync(id);
        if (period == null) return NotFound();
        vm.Period = period;
        vm.Report = null;

        if (file == null || file.Length == 0 || file.Length > MaxImportBytes
            || !Path.GetExtension(file.FileName).Equals(".xlsx", StringComparison.OrdinalIgnoreCase))
        {
            ModelState.AddModelError(string.Empty, _t["Err_InvalidFile"]);
            return View(vm);
        }

        await using var ms = new MemoryStream();
        await file.CopyToAsync(ms);
        ms.Position = 0;

        vm.Report = await _import.ImportAsync(ms, id, new MonthlyImportOptionsDto
        {
            OverwriteExisting = vm.OverwriteExisting, DryRun = mode != "import"
        });
        if (vm.Report.FileUnreadable)
        {
            ModelState.AddModelError(string.Empty, _t["Err_FileUnreadable"]);
            vm.Report = null;
        }
        return View(vm);
    }

    private Task<bool> CanEditAsync() =>
        _permissions.HasPermissionAsync(User, Permissions.MonthlyInputsEdit);
}
