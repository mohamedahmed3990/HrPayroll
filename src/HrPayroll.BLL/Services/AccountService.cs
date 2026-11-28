using HrPayroll.BLL.Common;
using HrPayroll.BLL.Dtos;
using HrPayroll.BLL.Services.Interfaces;
using HrPayroll.DAL.Entities;
using Microsoft.AspNetCore.Identity;

namespace HrPayroll.BLL.Services;

public class AccountService : IAccountService
{
    private readonly UserManager<ApplicationUser> _users;
    private readonly SignInManager<ApplicationUser> _signIn;
    private readonly IAuditService _audit;

    public AccountService(UserManager<ApplicationUser> users, SignInManager<ApplicationUser> signIn, IAuditService audit)
    {
        _users = users;
        _signIn = signIn;
        _audit = audit;
    }

    public async Task<LoginStatus> LoginAsync(string email, string password, bool rememberMe)
    {
        var user = await _users.FindByEmailAsync(email);
        if (user == null)
        {
            await _audit.LogAsync("LoginFailed", "User", null, userName: email);
            return LoginStatus.InvalidCredentials;
        }

        // Check the password first (counts toward lockout) so a disabled account is only revealed to someone who knows the password.
        var check = await _signIn.CheckPasswordSignInAsync(user, password, lockoutOnFailure: true);
        if (check.IsLockedOut)
        {
            await _audit.LogAsync("LoginLockedOut", "User", user.Id, userId: user.Id, userName: user.UserName);
            return LoginStatus.LockedOut;
        }
        if (!check.Succeeded)
        {
            await _audit.LogAsync("LoginFailed", "User", user.Id, userId: user.Id, userName: user.UserName);
            return LoginStatus.InvalidCredentials;
        }
        if (!user.IsActive)
        {
            await _audit.LogAsync("LoginBlockedInactive", "User", user.Id, userId: user.Id, userName: user.UserName);
            return LoginStatus.Inactive;
        }

        await _signIn.SignInAsync(user, rememberMe);
        await _audit.LogAsync("Login", "User", user.Id, userId: user.Id, userName: user.UserName);
        return LoginStatus.Success;
    }

    public Task LogoutAsync() => _signIn.SignOutAsync();

    public async Task<OperationResult> ChangePasswordAsync(string userId, string currentPassword, string newPassword)
    {
        var user = await _users.FindByIdAsync(userId);
        if (user == null) return OperationResult.Fail("Err_NotFound");

        var result = await _users.ChangePasswordAsync(user, currentPassword, newPassword);
        if (!result.Succeeded)
            return OperationResult.Fail(result.Errors.Select(e => e.Description).ToArray());

        await _signIn.RefreshSignInAsync(user);   // keep this session alive after the security stamp changes
        await _audit.LogAsync("PasswordChanged", "User", user.Id, userId: user.Id, userName: user.UserName);
        return OperationResult.Ok();
    }
}
