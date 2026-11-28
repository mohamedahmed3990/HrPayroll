using HrPayroll.BLL.Services.Interfaces;
using HrPayroll.DAL.Constants;
using HrPayroll.Web.Authorization;
using HrPayroll.Web.ViewModels;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Localization;

namespace HrPayroll.Web.Controllers;

[HasPermission(Permissions.BranchesManage)]
public class BranchesController : Controller
{
    private readonly IBranchService _branches;
    private readonly IStringLocalizer<SharedResource> _t;

    public BranchesController(IBranchService branches, IStringLocalizer<SharedResource> t)
    {
        _branches = branches;
        _t = t;
    }

    public async Task<IActionResult> Index() => View(await _branches.GetAllAsync());

    [HttpGet]
    public IActionResult Create() => View("Form", new BranchFormViewModel());

    [HttpPost]
    public async Task<IActionResult> Create(BranchFormViewModel vm)
    {
        if (ModelState.IsValid)
        {
            var result = await _branches.CreateAsync(vm.ToDto());
            if (result.Succeeded)
            {
                TempData["Success"] = _t["Saved"].Value;
                return RedirectToAction(nameof(Index));
            }
            ModelState.AddResultErrors(result, _t);
        }
        return View("Form", vm);
    }

    [HttpGet]
    public async Task<IActionResult> Edit(int id)
    {
        var dto = await _branches.GetForEditAsync(id);
        if (dto == null) return NotFound();
        return View("Form", new BranchFormViewModel { Id = dto.Id, NameAr = dto.NameAr, NameEn = dto.NameEn, IsActive = dto.IsActive });
    }

    [HttpPost]
    public async Task<IActionResult> Edit(BranchFormViewModel vm)
    {
        if (ModelState.IsValid)
        {
            var result = await _branches.UpdateAsync(vm.ToDto());
            if (result.Succeeded)
            {
                TempData["Success"] = _t["Saved"].Value;
                return RedirectToAction(nameof(Index));
            }
            ModelState.AddResultErrors(result, _t);
        }
        return View("Form", vm);
    }

    [HttpPost]
    public async Task<IActionResult> Delete(int id)
    {
        var result = await _branches.DeleteAsync(id);
        if (result.Succeeded) TempData["Success"] = _t["Saved"].Value;
        else TempData["Error"] = string.Join(" ", result.Errors.Select(e => _t[e].Value));
        return RedirectToAction(nameof(Index));
    }
}
