using HrPayroll.BLL.Common;
using HrPayroll.BLL.Dtos;
using HrPayroll.BLL.Services.Interfaces;
using HrPayroll.DAL.Entities;
using HrPayroll.DAL.Repositories.Interfaces;

namespace HrPayroll.BLL.Services;

/// <summary>Company insurance share per employee (the hidden admin sheet), effective-dated like pay components.</summary>
public class CompanyShareService : ICompanyShareService
{
    private readonly IUnitOfWork _uow;
    private readonly IAuditService _audit;

    public CompanyShareService(IUnitOfWork uow, IAuditService audit)
    {
        _uow = uow;
        _audit = audit;
    }

    public async Task<List<CompanyShareRowDto>> GetOverviewAsync(string? search)
    {
        var employees = await _uow.Employees.SearchAsync(search, isActive: true);
        var shares = (await _uow.Repository<EmployeeCompanyShare>().GetAllAsync())
                     .GroupBy(s => s.EmployeeId).ToDictionary(g => g.Key, g => g.ToList());
        var today = DateTime.Today;

        return employees.Select(e =>
        {
            var current = Current(shares.GetValueOrDefault(e.Id), today);
            return new CompanyShareRowDto
            {
                EmployeeId = e.Id, Code = e.Code, Name = NameHelper.Pick(e.NameAr, e.NameEn),
                BranchName = NameHelper.Pick(e.Branch.NameAr, e.Branch.NameEn),
                SocialInsShare = current?.SocialInsShare ?? 0m, MedicalInsShare = current?.MedicalInsShare ?? 0m,
                EffectiveFrom = current?.EffectiveFrom
            };
        }).ToList();
    }

    public async Task<CompanyShareEditDto?> GetForEditAsync(int employeeId)
    {
        var emp = await _uow.Employees.GetByIdAsync(employeeId);
        if (emp == null) return null;

        var rows = (await _uow.Repository<EmployeeCompanyShare>().FindAsync(s => s.EmployeeId == employeeId))
                   .OrderByDescending(s => s.EffectiveFrom).ToList();
        var current = Current(rows, DateTime.Today);

        return new CompanyShareEditDto
        {
            EmployeeId = emp.Id, Code = emp.Code, Name = NameHelper.Pick(emp.NameAr, emp.NameEn),
            SocialInsShare = current?.SocialInsShare ?? 0m, MedicalInsShare = current?.MedicalInsShare ?? 0m,
            History = rows.Select(s => new CompanyShareHistoryDto
            {
                EffectiveFrom = s.EffectiveFrom, SocialInsShare = s.SocialInsShare,
                MedicalInsShare = s.MedicalInsShare, ChangedBy = s.UpdatedBy ?? s.CreatedBy
            }).ToList()
        };
    }

    public async Task<OperationResult> SaveAsync(int employeeId, DateTime effectiveFrom, decimal social, decimal medical)
    {
        if (effectiveFrom == default) return OperationResult.Fail("Err_DateRequired");
        if (social < 0 || medical < 0) return OperationResult.Fail("Err_NegativeAmount");
        if (await _uow.Employees.GetByIdAsync(employeeId) == null) return OperationResult.Fail("Err_NotFound");

        var date = effectiveFrom.Date;
        social = Math.Round(social, 2);
        medical = Math.Round(medical, 2);

        var repo = _uow.Repository<EmployeeCompanyShare>();
        var existing = await repo.FirstOrDefaultAsync(s => s.EmployeeId == employeeId && s.EffectiveFrom == date);
        object? old = null;
        if (existing != null)
        {
            if (existing.SocialInsShare == social && existing.MedicalInsShare == medical) return OperationResult.Ok();
            old = new { existing.SocialInsShare, existing.MedicalInsShare };
            existing.SocialInsShare = social;
            existing.MedicalInsShare = medical;
            repo.Update(existing);
        }
        else
        {
            await repo.AddAsync(new EmployeeCompanyShare
            {
                EmployeeId = employeeId, EffectiveFrom = date, SocialInsShare = social, MedicalInsShare = medical
            });
        }

        await _uow.CommitAsync();
        await _audit.LogAsync("Update", "CompanyShare", employeeId.ToString(), old,
            new { EffectiveFrom = date.ToString("yyyy-MM-dd"), SocialInsShare = social, MedicalInsShare = medical });
        return OperationResult.Ok();
    }

    /// <summary>The latest share that started on or before the date.</summary>
    internal static EmployeeCompanyShare? Current(IEnumerable<EmployeeCompanyShare>? rows, DateTime date) =>
        rows?.Where(s => s.EffectiveFrom.Date <= date.Date).OrderByDescending(s => s.EffectiveFrom).FirstOrDefault();
}
