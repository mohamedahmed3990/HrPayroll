using System.Security.Claims;
using HrPayroll.BLL.Services.Interfaces;
using HrPayroll.DAL.Constants;
using HrPayroll.DAL.Entities;
using HrPayroll.DAL.Repositories.Interfaces;
using Microsoft.Extensions.Caching.Memory;

namespace HrPayroll.BLL.Services;

public class PermissionService : IPermissionService
{
    private const string CacheKey = "role-permissions";
    private readonly IUnitOfWork _uow;
    private readonly IMemoryCache _cache;

    public PermissionService(IUnitOfWork uow, IMemoryCache cache)
    {
        _uow = uow;
        _cache = cache;
    }

    public async Task<bool> HasPermissionAsync(ClaimsPrincipal user, string permission)
    {
        if (user.Identity?.IsAuthenticated != true) return false;

        var roles = user.FindAll(ClaimTypes.Role).Select(c => c.Value).ToList();
        if (roles.Contains(AppRoles.Admin)) return true;   // Admin is never locked out by a permission edit

        var map = await LoadAsync();
        return roles.Any(r => map.TryGetValue(r, out var set) && set.Contains(permission));
    }

    public void Invalidate() => _cache.Remove(CacheKey);

    private async Task<Dictionary<string, HashSet<string>>> LoadAsync()
    {
        if (_cache.TryGetValue(CacheKey, out Dictionary<string, HashSet<string>>? cached) && cached != null)
            return cached;

        var rows = await _uow.Repository<RolePermission>().GetAllAsync();
        var map = rows.GroupBy(r => r.RoleName)
                      .ToDictionary(g => g.Key, g => g.Select(x => x.PermissionKey).ToHashSet());
        _cache.Set(CacheKey, map, TimeSpan.FromMinutes(10));
        return map;
    }
}
