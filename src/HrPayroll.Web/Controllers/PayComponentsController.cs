using HrPayroll.BLL.Dtos;
using HrPayroll.BLL.Services.Interfaces;
using HrPayroll.DAL.Constants;
using HrPayroll.DAL.Enums;
using HrPayroll.Web.Authorization;
using HrPayroll.Web.ViewModels;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Rendering;
using Microsoft.Extensions.Localization;

namespace HrPayroll.Web.Controllers;

[HasPermission(Permissions.ComponentsManage)]
public class PayComponentsController : Controller
{
    private readonly IPayComponentService _components;
    private readonly IStringLocalizer<SharedResource> _t;

    public PayComponentsController(IPayComponentService components, IStringLocalizer<SharedResource> t)
    {
        _components = components;
        _t = t;
    }

    public async Task<IActionResult> Index() => View(await _components.GetAllAsync());

    [HttpGet]
    public IActionResult Create()
    {
        var vm = new PayComponentFormViewModel();
        FillOptions(vm);
        return View("Form", vm);
    }

    [HttpPost]
    public async Task<IActionResult> Create(PayComponentFormViewModel vm)
    {
        if (ModelState.IsValid)
        {
            var result = await _components.CreateAsync(vm.ToDto());
            if (result.Succeeded)
            {
                TempData["Success"] = _t["Saved"].Value;
                return RedirectToAction(nameof(Index));
            }
            ModelState.AddResultErrors(result, _t);
        }
        FillOptions(vm);
        return View("Form", vm);
    }

    [HttpGet]
    public async Task<IActionResult> Edit(int id)
    {
        var dto = await _components.GetForEditAsync(id);
        if (dto == null) return NotFound();
        var vm = PayComponentFormViewModel.From(dto);
        FillOptions(vm);
        return View("Form", vm);
    }

    [HttpPost]
    public async Task<IActionResult> Edit(PayComponentFormViewModel vm)
    {
        ModelState.Remove(nameof(vm.Code));   // the code is immutable
        if (ModelState.IsValid)
        {
            var result = await _components.UpdateAsync(vm.ToDto());
            if (result.Succeeded)
            {
                TempData["Success"] = _t["Saved"].Value;
                return RedirectToAction(nameof(Index));
            }
            ModelState.AddResultErrors(result, _t);
        }

        // Re-display with the facts the form does not post (code, lock state)
        var current = vm.Id == null ? null : await _components.GetForEditAsync(vm.Id.Value);
        if (current == null) return NotFound();
        vm.Code = current.Code;
        vm.IsSystem = current.IsSystem;
        vm.UsageCount = current.UsageCount;
        if (vm.TypeLocked) { vm.Kind = current.Kind; vm.Source = current.Source; vm.CalcType = current.CalcType; }
        FillOptions(vm);
        return View("Form", vm);
    }

    [HttpPost]
    public async Task<IActionResult> SetActive(int id, bool active) => Notify(await _components.SetActiveAsync(id, active));

    [HttpPost]
    public async Task<IActionResult> Delete(int id) => Notify(await _components.DeleteAsync(id));

    [HttpPost]
    public async Task<IActionResult> Move(int id, bool up) => Notify(await _components.MoveAsync(id, up), quiet: true);

    private IActionResult Notify(HrPayroll.BLL.Common.OperationResult result, bool quiet = false)
    {
        if (!result.Succeeded) TempData["Error"] = string.Join(" ", result.Errors.Select(e => _t[e].Value));
        else if (!quiet) TempData["Success"] = _t["Saved"].Value;
        return RedirectToAction(nameof(Index));
    }

    private void FillOptions(PayComponentFormViewModel vm)
    {
        vm.KindOptions = new List<SelectListItem>
        {
            new(_t["Kind.Earning"].Value, ((int)ComponentKind.Earning).ToString(), vm.Kind == ComponentKind.Earning),
            new(_t["Kind.Deduction"].Value, ((int)ComponentKind.Deduction).ToString(), vm.Kind == ComponentKind.Deduction),
            new(_t["Kind.CompanyContribution"].Value, ((int)ComponentKind.CompanyContribution).ToString(), vm.Kind == ComponentKind.CompanyContribution)
        };
        vm.SourceOptions = new List<SelectListItem>
        {
            new(_t["Source.Fixed"].Value, ((int)ComponentSource.Fixed).ToString(), vm.Source == ComponentSource.Fixed),
            new(_t["Source.Monthly"].Value, ((int)ComponentSource.Monthly).ToString(), vm.Source == ComponentSource.Monthly),
            new(_t["Source.Calculated"].Value, ((int)ComponentSource.Calculated).ToString(), vm.Source == ComponentSource.Calculated)
        };
        vm.CalcOptions = new List<SelectListItem>
        {
            new(_t["Calc.PercentOfInsuredSalary"].Value, ((int)CalcType.PercentOfInsuredSalary).ToString(), vm.CalcType == CalcType.PercentOfInsuredSalary)
        };
    }
}
