using System.Security.Claims;
using HrPayroll.BLL.Dtos;
using HrPayroll.BLL.Services.Interfaces;
using HrPayroll.Web.Authorization;
using HrPayroll.Web.ViewModels;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Localization;

namespace HrPayroll.Web.Controllers;

public class AccountController : Controller
{
    private readonly IAccountService _account;
    private readonly IStringLocalizer<SharedResource> _t;

    public AccountController(IAccountService account, IStringLocalizer<SharedResource> t)
    {
        _account = account;
        _t = t;
    }

    [AllowAnonymous, HttpGet]
    public IActionResult Login(string? returnUrl = null)
    {
        if (User.Identity?.IsAuthenticated == true) return RedirectToAction("Index", "Home");
        return View(new LoginViewModel { ReturnUrl = returnUrl });
    }

    [AllowAnonymous, HttpPost]
    public async Task<IActionResult> Login(LoginViewModel model)
    {
        if (!ModelState.IsValid) return View(model);

        var status = await _account.LoginAsync(model.Email.Trim(), model.Password, model.RememberMe);
        switch (status)
        {
            case LoginStatus.Success:
                // Only local URLs are accepted, which prevents open-redirect attacks.
                return Url.IsLocalUrl(model.ReturnUrl) ? LocalRedirect(model.ReturnUrl!) : RedirectToAction("Index", "Home");
            case LoginStatus.LockedOut:
                ModelState.AddModelError(string.Empty, _t["Err_LockedOut"]);
                break;
            case LoginStatus.Inactive:
                ModelState.AddModelError(string.Empty, _t["Err_Inactive"]);
                break;
            default:
                ModelState.AddModelError(string.Empty, _t["Err_InvalidLogin"]);
                break;
        }
        model.Password = string.Empty;
        return View(model);
    }

    [Authorize, HttpPost]
    public async Task<IActionResult> Logout()
    {
        await _account.LogoutAsync();
        return RedirectToAction(nameof(Login));
    }

    [Authorize, HttpGet]
    public IActionResult ChangePassword() => View(new ChangePasswordViewModel());

    [Authorize, HttpPost]
    public async Task<IActionResult> ChangePassword(ChangePasswordViewModel model)
    {
        if (!ModelState.IsValid) return View(model);

        var result = await _account.ChangePasswordAsync(User.FindFirstValue(ClaimTypes.NameIdentifier)!,
                                                        model.CurrentPassword, model.NewPassword);
        if (!result.Succeeded)
        {
            ModelState.AddResultErrors(result, _t);
            return View(model);
        }
        TempData["Success"] = _t["Saved"].Value;
        return RedirectToAction(nameof(ChangePassword));
    }

    [AllowAnonymous, HttpGet]
    public IActionResult AccessDenied()
    {
        Response.StatusCode = StatusCodes.Status403Forbidden;
        return View();
    }
}
