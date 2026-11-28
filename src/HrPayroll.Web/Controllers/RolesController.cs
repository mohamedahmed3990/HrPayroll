using HrPayroll.BLL.Services.Interfaces;
using HrPayroll.DAL.Constants;
using HrPayroll.Web.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Localization;

namespace HrPayroll.Web.Controllers;

[HasPermission(Permissions.RolesManage)]
public class RolesController : Controller
{
    private readonly IRoleService _roles;
    private readonly IStringLocalizer<SharedResource> _t;

    public RolesController(IRoleService roles, IStringLocalizer<SharedResource> t)
    {
        _roles = roles;
        _t = t;
    }

    public async Task<IActionResult> Index() => View(await _roles.GetMatrixAsync());

    // Checkboxes are posted as name="perm:{role}" value="{permission}".
    [HttpPost]
    public async Task<IActionResult> Save(IFormCollection form)
    {
        var granted = new Dictionary<string, List<string>>();
        foreach (var role in AppRoles.All)
            granted[role] = form["perm:" + role].Select(v => v ?? string.Empty).ToList();

        await _roles.SaveMatrixAsync(granted);
        TempData["Success"] = _t["Saved"].Value;
        return RedirectToAction(nameof(Index));
    }
}
