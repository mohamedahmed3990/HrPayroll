using HrPayroll.BLL.Common;
using HrPayroll.BLL.Dtos;
using HrPayroll.BLL.Services.Interfaces;
using HrPayroll.DAL.Entities;
using HrPayroll.DAL.Repositories.Interfaces;

namespace HrPayroll.BLL.Services;

public class BranchService : IBranchService
{
    private readonly IUnitOfWork _uow;
    private readonly IAuditService _audit;

    public BranchService(IUnitOfWork uow, IAuditService audit)
    {
        _uow = uow;
        _audit = audit;
    }

    public async Task<List<BranchDto>> GetAllAsync()
    {
        var branches = await _uow.Repository<Branch>().GetAllAsync();
        var employees = await _uow.Employees.GetAllAsync();
        var counts = employees.GroupBy(e => e.BranchId).ToDictionary(g => g.Key, g => g.Count());

        return branches.OrderBy(b => b.NameAr).Select(b => new BranchDto
        {
            Id = b.Id, NameAr = b.NameAr, NameEn = b.NameEn, Name = NameHelper.Pick(b.NameAr, b.NameEn),
            IsActive = b.IsActive, EmployeeCount = counts.GetValueOrDefault(b.Id)
        }).ToList();
    }

    public async Task<BranchFormDto?> GetForEditAsync(int id)
    {
        var b = await _uow.Repository<Branch>().GetByIdAsync(id);
        return b == null ? null : new BranchFormDto { Id = b.Id, NameAr = b.NameAr, NameEn = b.NameEn, IsActive = b.IsActive };
    }

    public async Task<List<OptionDto>> GetOptionsAsync(int? includeId = null)
    {
        var list = await _uow.Repository<Branch>().FindAsync(b => b.IsActive || b.Id == includeId);
        return list.OrderBy(b => b.NameAr)
                   .Select(b => new OptionDto { Id = b.Id, Text = NameHelper.Pick(b.NameAr, b.NameEn) })
                   .ToList();
    }

    public async Task<OperationResult<int>> CreateAsync(BranchFormDto dto)
    {
        var name = dto.NameAr.Trim();
        if (string.IsNullOrEmpty(name)) return OperationResult<int>.Fail("Err_Required");
        if (await _uow.Repository<Branch>().AnyAsync(b => b.NameAr == name))
            return OperationResult<int>.Fail("Err_BranchNameExists");

        var branch = new Branch { NameAr = name, NameEn = Clean(dto.NameEn), IsActive = dto.IsActive };
        await _uow.Repository<Branch>().AddAsync(branch);
        await _uow.CommitAsync();
        await _audit.LogAsync("Create", "Branch", branch.Id.ToString(), newValues: new { branch.NameAr, branch.NameEn, branch.IsActive });
        return OperationResult<int>.Ok(branch.Id);
    }

    public async Task<OperationResult> UpdateAsync(BranchFormDto dto)
    {
        var branch = dto.Id == null ? null : await _uow.Repository<Branch>().GetByIdAsync(dto.Id.Value);
        if (branch == null) return OperationResult.Fail("Err_NotFound");

        var name = dto.NameAr.Trim();
        if (string.IsNullOrEmpty(name)) return OperationResult.Fail("Err_Required");
        if (await _uow.Repository<Branch>().AnyAsync(b => b.NameAr == name && b.Id != branch.Id))
            return OperationResult.Fail("Err_BranchNameExists");

        var old = new { branch.NameAr, branch.NameEn, branch.IsActive };
        branch.NameAr = name;
        branch.NameEn = Clean(dto.NameEn);
        branch.IsActive = dto.IsActive;
        _uow.Repository<Branch>().Update(branch);
        await _uow.CommitAsync();
        await _audit.LogAsync("Update", "Branch", branch.Id.ToString(), old, new { branch.NameAr, branch.NameEn, branch.IsActive });
        return OperationResult.Ok();
    }

    public async Task<OperationResult> DeleteAsync(int id)
    {
        var branch = await _uow.Repository<Branch>().GetByIdAsync(id);
        if (branch == null) return OperationResult.Fail("Err_NotFound");
        if (await _uow.Employees.AnyAsync(e => e.BranchId == id)) return OperationResult.Fail("Err_BranchHasEmployees");

        _uow.Repository<Branch>().Remove(branch);   // soft delete
        await _uow.CommitAsync();
        await _audit.LogAsync("Delete", "Branch", id.ToString(), new { branch.NameAr, branch.NameEn });
        return OperationResult.Ok();
    }

    private static string? Clean(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();
}
