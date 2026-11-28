using HrPayroll.BLL.Services.Interfaces;
using HrPayroll.DAL.Constants;
using HrPayroll.Web.Authorization;
using HrPayroll.Web.ViewModels;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Localization;

namespace HrPayroll.Web.Controllers;

/// <summary>Company insurance share. Admin-only by default (permissions CompanyShare.View / CompanyShare.Edit).</summary>
public class CompanyShareController : Controller
{
    private readonly ICompanyShareService _shares;
    private readonly IPermissionService _permissions;
    private readonly IStringLocalizer<SharedResource> _t;

    public CompanyShareController(ICompanyShareService shares, IPermissionService permissions, IStringLocalizer<SharedResource> t)
    {
        _shares = shares;
        _permissions = permissions;
        _t = t;
    }

    [HasPermission(Permissions.CompanyShareView)]
    public async Task<IActionResult> Index(string? search) =>
        View(new CompanyShareIndexViewModel
        {
            Rows = await _shares.GetOverviewAsync(search), Search = search,
            CanEdit = await _permissions.HasPermissionAsync(User, Permissions.CompanyShareEdit)
        });

    [HttpGet, HasPermission(Permissions.CompanyShareView)]
    public async Task<IActionResult> Edit(int id)
    {
        var dto = await _shares.GetForEditAsync(id);
        if (dto == null) return NotFound();
        return View(new CompanyShareFormViewModel
        {
            EmployeeId = dto.EmployeeId, Code = dto.Code, Name = dto.Name, History = dto.History,
            SocialInsShare = dto.SocialInsShare, MedicalInsShare = dto.MedicalInsShare,
            CanEdit = await _permissions.HasPermissionAsync(User, Permissions.CompanyShareEdit)
        });
    }

    [HttpPost, HasPermission(Permissions.CompanyShareEdit)]
    public async Task<IActionResult> Edit(CompanyShareFormViewModel vm)
    {
        if (ModelState.IsValid)
        {
            var result = await _shares.SaveAsync(vm.EmployeeId, vm.EffectiveFrom!.Value, vm.SocialInsShare!.Value, vm.MedicalInsShare!.Value);
            if (result.Succeeded)
            {
                TempData["Success"] = _t["Saved"].Value;
                return RedirectToAction(nameof(Index));
            }
            ModelState.AddResultErrors(result, _t);
        }

        // Re-display with the read-only parts reloaded
        var dto = await _shares.GetForEditAsync(vm.EmployeeId);
        if (dto == null) return NotFound();
        vm.Code = dto.Code;
        vm.Name = dto.Name;
        vm.History = dto.History;
        vm.CanEdit = true;
        return View(vm);
    }
}
