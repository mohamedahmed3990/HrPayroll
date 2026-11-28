using HrPayroll.BLL.Services.Interfaces;

namespace HrPayroll.Web.Authorization;

/// <summary>For views: @if (await Perm.HasAsync(Permissions.UsersManage)) { ... }. Security is still enforced by the controllers.</summary>
public class PermissionViewHelper
{
    private readonly IPermissionService _permissions;
    private readonly IHttpContextAccessor _accessor;

    public PermissionViewHelper(IPermissionService permissions, IHttpContextAccessor accessor)
    {
        _permissions = permissions;
        _accessor = accessor;
    }

    public async Task<bool> HasAsync(string permission) =>
        _accessor.HttpContext is { } ctx && await _permissions.HasPermissionAsync(ctx.User, permission);

    public async Task<bool> HasAnyAsync(params string[] permissions)
    {
        foreach (var p in permissions) if (await HasAsync(p)) return true;
        return false;
    }
}
