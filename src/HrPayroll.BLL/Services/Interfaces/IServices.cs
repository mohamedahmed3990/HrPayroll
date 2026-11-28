using System.Security.Claims;
using HrPayroll.BLL.Common;
using HrPayroll.BLL.Dtos;

namespace HrPayroll.BLL.Services.Interfaces;

public interface IPermissionService
{
    /// <summary>True when any of the user's roles holds the permission. Admin always has every permission.</summary>
    Task<bool> HasPermissionAsync(ClaimsPrincipal user, string permission);
    /// <summary>Clears the cached role permissions after they are edited.</summary>
    void Invalidate();
}

public interface IAuditService
{
    Task LogAsync(string action, string entityName, string? entityId = null,
                  object? oldValues = null, object? newValues = null,
                  string? userId = null, string? userName = null);
}

public interface IAccountService
{
    Task<LoginStatus> LoginAsync(string email, string password, bool rememberMe);
    Task LogoutAsync();
    Task<OperationResult> ChangePasswordAsync(string userId, string currentPassword, string newPassword);
}

public interface IUserService
{
    Task<List<UserListItemDto>> GetAllAsync(string? search);
    Task<UserFormDto?> GetForEditAsync(string id);
    Task<OperationResult<string>> CreateAsync(UserFormDto dto);
    Task<OperationResult> UpdateAsync(UserFormDto dto);
    Task<OperationResult> ResetPasswordAsync(string id, string newPassword);
    /// <summary>
    /// Disables a login and ends its sessions (used when an employee is deactivated). Refuses to disable the last
    /// active administrator. Enabling it again is a deliberate step on the Users screen, never automatic.
    /// </summary>
    Task<OperationResult> DisableLoginAsync(string userId, string reason);
    /// <summary>Employees that have no login yet, plus the one already linked to the edited user.</summary>
    Task<List<EmployeeOptionDto>> GetEmployeeOptionsAsync(int? includeEmployeeId);
}

public interface IRoleService
{
    Task<PermissionMatrixDto> GetMatrixAsync();
    Task<OperationResult> SaveMatrixAsync(Dictionary<string, List<string>> granted);
}
