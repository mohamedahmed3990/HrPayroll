using HrPayroll.BLL.Dtos;
using HrPayroll.BLL.Services.Interfaces;
using HrPayroll.DAL.Constants;
using HrPayroll.Web.Authorization;
using HrPayroll.Web.ViewModels;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Rendering;
using Microsoft.Extensions.Localization;

namespace HrPayroll.Web.Controllers;

public class EmployeesController : Controller
{
    private const long MaxImportBytes = 10 * 1024 * 1024;

    private readonly IEmployeeService _employees;
    private readonly IBranchService _branches;
    private readonly IEmployeeImportService _import;
    private readonly IPermissionService _permissions;
    private readonly IStringLocalizer<SharedResource> _t;

    public EmployeesController(IEmployeeService employees, IBranchService branches, IEmployeeImportService import,
        IPermissionService permissions, IStringLocalizer<SharedResource> t)
    {
        _employees = employees;
        _branches = branches;
        _import = import;
        _permissions = permissions;
        _t = t;
    }

    // ---------- list ----------

    [HasPermission(Permissions.EmployeesView)]
    public async Task<IActionResult> Index(string? search, int? branchId, string status = "active", int page = 1, int? pageSize = null)
    {
        var size = PagerModel.NormalizePageSize(pageSize);
        var filter = new EmployeeFilterDto
        {
            Search = search, BranchId = branchId, Page = page, PageSize = size,
            IsActive = status switch { "inactive" => false, "all" => null, _ => true }
        };
        var result = await _employees.GetPagedAsync(filter);

        var route = new Dictionary<string, string> { ["status"] = status, ["pageSize"] = size.ToString() };
        if (!string.IsNullOrWhiteSpace(search)) route["search"] = search;
        if (branchId.HasValue) route["branchId"] = branchId.Value.ToString();

        return View(new EmployeeIndexViewModel
        {
            Result = result, Search = search, BranchId = branchId, Status = status,
            BranchOptions = (await _branches.GetOptionsAsync(branchId)).Select(b => new SelectListItem(b.Text, b.Id.ToString(), b.Id == branchId)).ToList(),
            CanEdit = await _permissions.HasPermissionAsync(User, Permissions.EmployeesEdit),
            Pager = new PagerModel
            {
                Page = result.Page, TotalPages = result.TotalPages, TotalCount = result.TotalCount, Route = route,
                PageSize = size
            }
        });
    }

    // ---------- details + pay components ----------

    [HasPermission(Permissions.EmployeesView)]
    public async Task<IActionResult> Details(int id)
    {
        var dto = await _employees.GetDetailsAsync(id);
        if (dto == null) return NotFound();
        return View(new EmployeeDetailsViewModel
        {
            Dto = dto,
            CanEdit = await _permissions.HasPermissionAsync(User, Permissions.EmployeesEdit),
            CanEditComponents = await _permissions.HasPermissionAsync(User, Permissions.EmployeeComponentsEdit)
        });
    }

    [HttpPost, HasPermission(Permissions.EmployeeComponentsEdit)]
    public async Task<IActionResult> SaveComponents(SaveComponentsViewModel vm)
    {
        if (vm.EffectiveFrom == null)
        {
            TempData["Error"] = _t["Err_DateRequired"].Value;
            return RedirectToAction(nameof(Details), new { id = vm.Id });
        }

        // A blank box means zero. Duplicate component ids in a tampered post are collapsed to the last value.
        var amounts = vm.Amounts.GroupBy(a => a.ComponentId).ToDictionary(g => g.Key, g => g.Last().Amount ?? 0m);
        var result = await _employees.SaveComponentsAsync(vm.Id, vm.EffectiveFrom.Value, amounts);

        if (!result.Succeeded) TempData["Error"] = string.Join(" ", result.Errors.Select(e => _t[e].Value));
        else if (result.Value!.Count == 0) TempData["Success"] = _t["NoChanges"].Value;
        else TempData["Success"] = _t["ComponentsUpdated", result.Value.Count].Value + ": "
            + string.Join(" | ", result.Value.Select(v => v.EffectiveTo == null
                ? _t["ValueSavedOpen", v.Name, v.Amount.ToString("N2"), v.EffectiveFrom.ToString("yyyy-MM-dd")].Value
                : _t["ValueSavedRange", v.Name, v.Amount.ToString("N2"), v.EffectiveFrom.ToString("yyyy-MM-dd"), v.EffectiveTo.Value.ToString("yyyy-MM-dd")].Value));
        return RedirectToAction(nameof(Details), new { id = vm.Id });
    }

    // ---------- create / edit ----------

    [HttpGet, HasPermission(Permissions.EmployeesEdit)]
    public async Task<IActionResult> Create()
    {
        var vm = new EmployeeFormViewModel();
        await FillBranchesAsync(vm);
        return View("Form", vm);
    }

    [HttpPost, HasPermission(Permissions.EmployeesEdit)]
    public async Task<IActionResult> Create(EmployeeFormViewModel vm)
    {
        if (ModelState.IsValid)
        {
            var result = await _employees.CreateAsync(vm.ToDto());
            if (result.Succeeded)
            {
                TempData["Success"] = _t["Saved"].Value;
                return RedirectToAction(nameof(Details), new { id = result.Value });   // next step: set the pay components
            }
            ModelState.AddResultErrors(result, _t);
        }
        await FillBranchesAsync(vm);
        return View("Form", vm);
    }

    [HttpGet, HasPermission(Permissions.EmployeesEdit)]
    public async Task<IActionResult> Edit(int id)
    {
        var dto = await _employees.GetForEditAsync(id);
        if (dto == null) return NotFound();
        var vm = EmployeeFormViewModel.From(dto);
        await FillBranchesAsync(vm);
        return View("Form", vm);
    }

    [HttpPost, HasPermission(Permissions.EmployeesEdit)]
    public async Task<IActionResult> Edit(EmployeeFormViewModel vm)
    {
        ModelState.Remove(nameof(vm.Code));   // the code is immutable; the stored one is used
        if (ModelState.IsValid)
        {
            var result = await _employees.UpdateAsync(vm.ToDto());
            if (result.Succeeded)
            {
                TempData["Success"] = _t["Saved"].Value;
                return RedirectToAction(nameof(Details), new { id = vm.Id });
            }
            ModelState.AddResultErrors(result, _t);
        }
        var current = vm.Id == null ? null : await _employees.GetForEditAsync(vm.Id.Value);
        if (current == null) return NotFound();
        vm.Code = current.Code;
        await FillBranchesAsync(vm);
        return View("Form", vm);
    }

    [HttpPost, HasPermission(Permissions.EmployeesEdit)]
    public async Task<IActionResult> SetActive(int id, bool active)
    {
        var result = await _employees.SetActiveAsync(id, active);
        if (result.Succeeded) TempData["Success"] = _t["Saved"].Value;
        else TempData["Error"] = string.Join(" ", result.Errors.Select(e => _t[e].Value));
        return RedirectToAction(nameof(Details), new { id });
    }

    [HttpPost, HasPermission(Permissions.EmployeesEdit)]
    public async Task<IActionResult> Delete(int id)
    {
        var result = await _employees.DeleteAsync(id);
        if (result.Succeeded)
        {
            TempData["Success"] = _t["Saved"].Value;
            return RedirectToAction(nameof(Index));
        }
        TempData["Error"] = string.Join(" ", result.Errors.Select(e => _t[e].Value));
        return RedirectToAction(nameof(Details), new { id });
    }

    // ---------- Excel import ----------

    [HttpGet, HasPermission(Permissions.EmployeesEdit), HasPermission(Permissions.EmployeeComponentsEdit)]
    public IActionResult Import() => View(new ImportViewModel());

    [HttpPost, HasPermission(Permissions.EmployeesEdit), HasPermission(Permissions.EmployeeComponentsEdit)]
    [RequestSizeLimit(MaxImportBytes)]
    public async Task<IActionResult> Import(ImportViewModel vm, IFormFile? file, string mode = "validate")
    {
        vm.Report = null;

        if (file == null || file.Length == 0 || file.Length > MaxImportBytes
            || !Path.GetExtension(file.FileName).Equals(".xlsx", StringComparison.OrdinalIgnoreCase))
        {
            ModelState.AddModelError(string.Empty, _t["Err_InvalidFile"]);
            return View(vm);
        }
        if (vm.EffectiveFrom == null)
        {
            ModelState.AddModelError(nameof(vm.EffectiveFrom), _t["Err_DateRequired"]);
            return View(vm);
        }

        await using var ms = new MemoryStream();
        await file.CopyToAsync(ms);
        ms.Position = 0;

        vm.Report = await _import.ImportAsync(ms, new ImportOptionsDto
        {
            EffectiveFrom = vm.EffectiveFrom.Value, UpdateExisting = vm.UpdateExisting, DryRun = mode != "import"
        });
        if (vm.Report.FileUnreadable)
        {
            ModelState.AddModelError(string.Empty, _t["Err_FileUnreadable"]);
            vm.Report = null;
        }
        return View(vm);
    }

    private async Task FillBranchesAsync(EmployeeFormViewModel vm) =>
        vm.BranchOptions = (await _branches.GetOptionsAsync(vm.BranchId))
            .Select(b => new SelectListItem(b.Text, b.Id.ToString(), b.Id == vm.BranchId)).ToList();
}
