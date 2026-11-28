using HrPayroll.BLL.Services.Interfaces;
using HrPayroll.DAL.Constants;
using HrPayroll.Web.Authorization;
using HrPayroll.Web.ViewModels;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Rendering;
using Microsoft.Extensions.Localization;

namespace HrPayroll.Web.Controllers;

[HasPermission(Permissions.UsersManage)]
public class UsersController : Controller
{
    private readonly IUserService _users;
    private readonly IStringLocalizer<SharedResource> _t;

    public UsersController(IUserService users, IStringLocalizer<SharedResource> t)
    {
        _users = users;
        _t = t;
    }

    public async Task<IActionResult> Index(string? search)
    {
        ViewBag.Search = search;
        return View(await _users.GetAllAsync(search));
    }

    [HttpGet]
    public async Task<IActionResult> Create()
    {
        // Manager is the default: an Employee-role user needs a linked employee, which is the rarer case.
        var vm = new UserFormViewModel { Role = AppRoles.Manager };
        await FillOptionsAsync(vm);
        return View("Form", vm);
    }

    [HttpPost]
    public async Task<IActionResult> Create(UserFormViewModel vm)
    {
        if (string.IsNullOrWhiteSpace(vm.Password))
            ModelState.AddModelError(nameof(vm.Password), _t["Err_Required"]);

        if (ModelState.IsValid)
        {
            var result = await _users.CreateAsync(vm.ToDto());
            if (result.Succeeded)
            {
                TempData["Success"] = _t["Saved"].Value;
                return RedirectToAction(nameof(Index));
            }
            ModelState.AddResultErrors(result, _t);
        }
        await FillOptionsAsync(vm);
        return View("Form", vm);
    }

    [HttpGet]
    public async Task<IActionResult> Edit(string id)
    {
        var dto = await _users.GetForEditAsync(id);
        if (dto == null) return NotFound();

        var vm = new UserFormViewModel
        {
            Id = dto.Id, Email = dto.Email, FullName = dto.FullName, Role = dto.Role,
            IsActive = dto.IsActive, EmployeeId = dto.EmployeeId
        };
        await FillOptionsAsync(vm);
        return View("Form", vm);
    }

    [HttpPost]
    public async Task<IActionResult> Edit(UserFormViewModel vm)
    {
        // Password fields do not apply when editing.
        ModelState.Remove(nameof(vm.Password));
        ModelState.Remove(nameof(vm.ConfirmPassword));

        if (ModelState.IsValid)
        {
            var result = await _users.UpdateAsync(vm.ToDto());
            if (result.Succeeded)
            {
                TempData["Success"] = _t["Saved"].Value;
                return RedirectToAction(nameof(Index));
            }
            ModelState.AddResultErrors(result, _t);
        }
        await FillOptionsAsync(vm);
        return View("Form", vm);
    }

    [HttpGet]
    public async Task<IActionResult> ResetPassword(string id)
    {
        var dto = await _users.GetForEditAsync(id);
        if (dto == null) return NotFound();
        return View(new ResetPasswordViewModel { Id = dto.Id!, UserText = $"{dto.FullName} ({dto.Email})" });
    }

    [HttpPost]
    public async Task<IActionResult> ResetPassword(ResetPasswordViewModel vm)
    {
        if (ModelState.IsValid)
        {
            var result = await _users.ResetPasswordAsync(vm.Id, vm.NewPassword);
            if (result.Succeeded)
            {
                TempData["Success"] = _t["Saved"].Value;
                return RedirectToAction(nameof(Index));
            }
            ModelState.AddResultErrors(result, _t);
        }
        return View(vm);
    }

    private async Task FillOptionsAsync(UserFormViewModel vm)
    {
        vm.RoleOptions = AppRoles.All
            .Select(r => new SelectListItem(_t["Role." + r].Value, r, r == vm.Role)).ToList();
        vm.EmployeeOptions = (await _users.GetEmployeeOptionsAsync(vm.EmployeeId))
            .Select(e => new SelectListItem(e.Text, e.Id.ToString(), e.Id == vm.EmployeeId)).ToList();
    }
}
