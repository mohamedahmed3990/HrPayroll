using System.Globalization;
using HrPayroll.BLL.Common;
using HrPayroll.BLL.Dtos;
using HrPayroll.BLL.Services.Interfaces;
using HrPayroll.DAL.Constants;
using HrPayroll.DAL.Entities;
using HrPayroll.DAL.Repositories.Interfaces;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace HrPayroll.BLL.Services;

public class UserService : IUserService
{
    private readonly UserManager<ApplicationUser> _users;
    private readonly IUnitOfWork _uow;
    private readonly IAuditService _audit;

    public UserService(UserManager<ApplicationUser> users, IUnitOfWork uow, IAuditService audit)
    {
        _users = users;
        _uow = uow;
        _audit = audit;
    }

    public async Task<List<UserListItemDto>> GetAllAsync(string? search)
    {
        var q = _users.Users.AsNoTracking();
        if (!string.IsNullOrWhiteSpace(search))
        {
            var s = search.Trim();
            q = q.Where(u => u.Email!.Contains(s) || u.FullName.Contains(s));
        }
        var users = await q.OrderBy(u => u.FullName).ToListAsync();

        var linked = (await _uow.Employees.FindAsync(e => e.UserId != null))
                     .ToDictionary(e => e.UserId!, e => $"{e.Code} - {EmployeeName(e)}");

        var result = new List<UserListItemDto>();
        foreach (var u in users)
        {
            var roles = await _users.GetRolesAsync(u);
            result.Add(new UserListItemDto
            {
                Id = u.Id, Email = u.Email ?? string.Empty, FullName = u.FullName,
                Role = roles.FirstOrDefault(), IsActive = u.IsActive,
                IsLockedOut = u.LockoutEnd.HasValue && u.LockoutEnd > DateTimeOffset.UtcNow,
                EmployeeText = linked.GetValueOrDefault(u.Id)
            });
        }
        return result;
    }

    public async Task<UserFormDto?> GetForEditAsync(string id)
    {
        var u = await _users.FindByIdAsync(id);
        if (u == null) return null;
        var roles = await _users.GetRolesAsync(u);
        var emp = await _uow.Employees.FirstOrDefaultAsync(e => e.UserId == u.Id);
        return new UserFormDto
        {
            Id = u.Id, Email = u.Email ?? string.Empty, FullName = u.FullName,
            Role = roles.FirstOrDefault() ?? string.Empty, IsActive = u.IsActive, EmployeeId = emp?.Id
        };
    }

    public async Task<OperationResult<string>> CreateAsync(UserFormDto dto)
    {
        var check = await ValidateRoleAndEmployeeAsync(dto, existingUserId: null);
        if (!check.Succeeded) return OperationResult<string>.Fail(check.Errors.ToArray());
        if (string.IsNullOrWhiteSpace(dto.Password)) return OperationResult<string>.Fail("Err_Required");

        var user = new ApplicationUser
        {
            UserName = dto.Email.Trim(), Email = dto.Email.Trim(), EmailConfirmed = true,
            FullName = dto.FullName.Trim(), IsActive = dto.IsActive
        };
        var created = await _users.CreateAsync(user, dto.Password);
        if (!created.Succeeded)
            return OperationResult<string>.Fail(created.Errors.Select(e => e.Description).ToArray());

        await _users.AddToRoleAsync(user, dto.Role);
        await ApplyEmployeeLinkAsync(user.Id, dto.EmployeeId);
        await _audit.LogAsync("Create", "User", user.Id, newValues: new { user.Email, user.FullName, dto.Role, dto.IsActive, dto.EmployeeId });
        return OperationResult<string>.Ok(user.Id);
    }

    public async Task<OperationResult> UpdateAsync(UserFormDto dto)
    {
        var user = dto.Id == null ? null : await _users.FindByIdAsync(dto.Id);
        if (user == null) return OperationResult.Fail("Err_NotFound");

        var check = await ValidateRoleAndEmployeeAsync(dto, user.Id);
        if (!check.Succeeded) return check;

        var oldRoles = await _users.GetRolesAsync(user);
        var wasAdmin = oldRoles.Contains(AppRoles.Admin);
        var staysActiveAdmin = dto.Role == AppRoles.Admin && dto.IsActive;
        if (wasAdmin && user.IsActive && !staysActiveAdmin && await OtherActiveAdminCountAsync(user.Id) == 0)
            return OperationResult.Fail("Err_LastAdmin");

        var old = new { user.Email, user.FullName, Role = oldRoles.FirstOrDefault(), user.IsActive };
        var stampChanged = user.IsActive != dto.IsActive || !oldRoles.Contains(dto.Role);

        user.FullName = dto.FullName.Trim();
        user.IsActive = dto.IsActive;
        if (!string.Equals(user.Email, dto.Email.Trim(), StringComparison.OrdinalIgnoreCase))
        {
            await _users.SetEmailAsync(user, dto.Email.Trim());
            await _users.SetUserNameAsync(user, dto.Email.Trim());
        }
        var updated = await _users.UpdateAsync(user);
        if (!updated.Succeeded)
            return OperationResult.Fail(updated.Errors.Select(e => e.Description).ToArray());

        if (!oldRoles.Contains(dto.Role) || oldRoles.Count != 1)
        {
            await _users.RemoveFromRolesAsync(user, oldRoles);
            await _users.AddToRoleAsync(user, dto.Role);
        }
        await ApplyEmployeeLinkAsync(user.Id, dto.EmployeeId);

        // Forces existing sessions to refresh their roles or sign out when the account is disabled.
        if (stampChanged) await _users.UpdateSecurityStampAsync(user);

        await _audit.LogAsync("Update", "User", user.Id, old,
            new { user.Email, user.FullName, dto.Role, user.IsActive, dto.EmployeeId });
        return OperationResult.Ok();
    }

    public async Task<OperationResult> ResetPasswordAsync(string id, string newPassword)
    {
        var user = await _users.FindByIdAsync(id);
        if (user == null) return OperationResult.Fail("Err_NotFound");

        var token = await _users.GeneratePasswordResetTokenAsync(user);
        var result = await _users.ResetPasswordAsync(user, token, newPassword);
        if (!result.Succeeded)
            return OperationResult.Fail(result.Errors.Select(e => e.Description).ToArray());

        await _users.SetLockoutEndDateAsync(user, null);   // an admin reset also clears a lockout
        await _users.ResetAccessFailedCountAsync(user);
        await _audit.LogAsync("PasswordReset", "User", user.Id);
        return OperationResult.Ok();
    }

    public async Task<OperationResult> DisableLoginAsync(string userId, string reason)
    {
        var user = await _users.FindByIdAsync(userId);
        if (user == null || !user.IsActive) return OperationResult.Ok();   // nothing to do

        if (await _users.IsInRoleAsync(user, AppRoles.Admin) && await OtherActiveAdminCountAsync(user.Id) == 0)
            return OperationResult.Fail("Err_LastAdmin");

        user.IsActive = false;
        var updated = await _users.UpdateAsync(user);
        if (!updated.Succeeded) return OperationResult.Fail(updated.Errors.Select(e => e.Description).ToArray());

        await _users.UpdateSecurityStampAsync(user);   // signs out open sessions at the next check (within a minute)
        await _audit.LogAsync("DisableLogin", "User", user.Id, newValues: new { user.Email, Reason = reason });
        return OperationResult.Ok();
    }

    public async Task<List<EmployeeOptionDto>> GetEmployeeOptionsAsync(int? includeEmployeeId)
    {
        var list = await _uow.Employees.FindAsync(e => e.IsActive && (e.UserId == null || e.Id == includeEmployeeId));
        return list.OrderBy(e => e.Code)
                   .Select(e => new EmployeeOptionDto { Id = e.Id, Text = $"{e.Code} - {EmployeeName(e)}" })
                   .ToList();
    }

    // ---------- helpers ----------

    private static string EmployeeName(Employee e) =>
        CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "en" && !string.IsNullOrWhiteSpace(e.NameEn)
            ? e.NameEn! : e.NameAr;

    private async Task<int> OtherActiveAdminCountAsync(string excludeUserId) =>
        (await _users.GetUsersInRoleAsync(AppRoles.Admin)).Count(u => u.IsActive && u.Id != excludeUserId);

    private async Task<OperationResult> ValidateRoleAndEmployeeAsync(UserFormDto dto, string? existingUserId)
    {
        if (!AppRoles.All.Contains(dto.Role)) return OperationResult.Fail("Err_InvalidRole");
        if (dto.Role == AppRoles.Employee && dto.EmployeeId == null) return OperationResult.Fail("Err_EmployeeRequired");

        if (dto.EmployeeId.HasValue)
        {
            var emp = await _uow.Employees.GetByIdAsync(dto.EmployeeId.Value);
            if (emp == null) return OperationResult.Fail("Err_NotFound");
            if (emp.UserId != null && emp.UserId != existingUserId) return OperationResult.Fail("Err_EmployeeTaken");
        }
        return OperationResult.Ok();
    }

    /// <summary>Makes Employee.UserId match the chosen employee, clearing any previous link of this user.</summary>
    private async Task ApplyEmployeeLinkAsync(string userId, int? employeeId)
    {
        var current = await _uow.Employees.FirstOrDefaultAsync(e => e.UserId == userId);
        if (current != null && current.Id != employeeId)
        {
            current.UserId = null;
            _uow.Employees.Update(current);
        }
        if (employeeId.HasValue && current?.Id != employeeId)
        {
            var emp = await _uow.Employees.GetByIdAsync(employeeId.Value);
            if (emp != null)
            {
                emp.UserId = userId;
                _uow.Employees.Update(emp);
            }
        }
        await _uow.CommitAsync();
    }
}
