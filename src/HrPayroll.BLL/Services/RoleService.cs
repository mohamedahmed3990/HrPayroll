using HrPayroll.BLL.Common;
using HrPayroll.BLL.Dtos;
using HrPayroll.BLL.Services.Interfaces;
using HrPayroll.DAL.Constants;
using HrPayroll.DAL.Entities;
using HrPayroll.DAL.Repositories.Interfaces;

namespace HrPayroll.BLL.Services;

public class RoleService : IRoleService
{
    private readonly IUnitOfWork _uow;
    private readonly IPermissionService _permissions;
    private readonly IAuditService _audit;

    public RoleService(IUnitOfWork uow, IPermissionService permissions, IAuditService audit)
    {
        _uow = uow;
        _permissions = permissions;
        _audit = audit;
    }

    public async Task<PermissionMatrixDto> GetMatrixAsync()
    {
        var rows = await _uow.Repository<RolePermission>().GetAllAsync();
        var dto = new PermissionMatrixDto
        {
            Roles = AppRoles.All.ToList(),
            Permissions = Permissions.All.ToList()
        };
        foreach (var role in dto.Roles)
            dto.Granted[role] = role == AppRoles.Admin
                ? Permissions.All.ToHashSet()   // Admin always holds everything
                : rows.Where(r => r.RoleName == role).Select(r => r.PermissionKey).ToHashSet();
        return dto;
    }

    public async Task<OperationResult> SaveMatrixAsync(Dictionary<string, List<string>> granted)
    {
        var repo = _uow.Repository<RolePermission>();
        var existing = await repo.GetAllAsync();
        var before = existing.GroupBy(r => r.RoleName).ToDictionary(g => g.Key, g => g.Select(x => x.PermissionKey).OrderBy(x => x).ToList());
        var after = new Dictionary<string, List<string>>();

        // Admin is implicit and never edited; unknown roles or keys are ignored.
        foreach (var role in AppRoles.All.Where(r => r != AppRoles.Admin))
        {
            var wanted = (granted.GetValueOrDefault(role) ?? new List<string>())
                         .Where(Permissions.All.Contains).Distinct().ToHashSet();
            after[role] = wanted.OrderBy(x => x).ToList();

            var current = existing.Where(r => r.RoleName == role).ToList();
            foreach (var row in current.Where(r => !wanted.Contains(r.PermissionKey)))
                repo.Remove(row);
            foreach (var key in wanted.Where(k => current.All(r => r.PermissionKey != k)))
                await repo.AddAsync(new RolePermission { RoleName = role, PermissionKey = key });
        }

        await _uow.CommitAsync();
        _permissions.Invalidate();
        await _audit.LogAsync("Update", "RolePermissions", null, before, after);
        return OperationResult.Ok();
    }
}
