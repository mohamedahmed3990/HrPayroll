using HrPayroll.DAL.Common;
using HrPayroll.DAL.Data;
using HrPayroll.DAL.Entities;
using HrPayroll.DAL.Enums;
using HrPayroll.DAL.Repositories.Interfaces;
using Microsoft.EntityFrameworkCore;

namespace HrPayroll.DAL.Repositories;

public class EmployeeRepository : GenericRepository<Employee>, IEmployeeRepository
{
    public EmployeeRepository(AppDbContext context) : base(context) { }

    public async Task<PagedResult<Employee>> GetPagedAsync(string? search, int? branchId, bool? isActive, int page, int pageSize)
    {
        page = Math.Max(page, 1);
        var all = pageSize <= 0;                  // 0 = every matching employee on one page
        if (!all) pageSize = Math.Clamp(pageSize, 1, 200);

        var q = Set.AsNoTracking().Include(e => e.Branch).AsQueryable();
        if (!string.IsNullOrWhiteSpace(search))
        {
            var s = search.Trim();
            q = q.Where(e => e.Code.Contains(s) || e.NameAr.Contains(s) || (e.NameEn != null && e.NameEn.Contains(s))
                             || (e.AccountNumber != null && e.AccountNumber.Contains(s)));
        }
        if (branchId.HasValue) q = q.Where(e => e.BranchId == branchId.Value);
        if (isActive.HasValue) q = q.Where(e => e.IsActive == isActive.Value);

        var total = await q.CountAsync();
        if (all)
        {
            var everyone = await q.OrderBy(e => e.Code).ToListAsync();
            return new PagedResult<Employee> { Items = everyone, TotalCount = total, Page = 1, PageSize = Math.Max(total, 1) };
        }
        var items = await q.OrderBy(e => e.Code).Skip((page - 1) * pageSize).Take(pageSize).ToListAsync();
        return new PagedResult<Employee> { Items = items, TotalCount = total, Page = page, PageSize = pageSize };
    }

    public Task<Employee?> GetByCodeAsync(string code) =>
        Set.Include(e => e.Branch).FirstOrDefaultAsync(e => e.Code == code);

    public Task<Employee?> GetByUserIdAsync(string userId) =>
        Set.Include(e => e.Branch).FirstOrDefaultAsync(e => e.UserId == userId);

    public Task<Employee?> GetWithComponentsAsync(int id) =>
        Set.Include(e => e.Branch)
           .Include(e => e.Components).ThenInclude(c => c.Component)
           .FirstOrDefaultAsync(e => e.Id == id);

    public Task<bool> CodeExistsAsync(string code, int? excludeId = null) =>
        Set.AnyAsync(e => e.Code == code && (excludeId == null || e.Id != excludeId));

    public Task<bool> AccountNumberExistsAsync(string accountNumber, int? excludeId = null)
    {
        var key = accountNumber.Replace(" ", "").Replace("-", "").ToUpperInvariant();
        return Set.AnyAsync(e => e.AccountNumber != null
                                 && e.AccountNumber.Replace(" ", "").Replace("-", "").ToUpper() == key
                                 && (excludeId == null || e.Id != excludeId));
    }

    /// <summary>Next sequential numeric code (max existing numeric code + 1), zero-padded to 4 digits.</summary>
    public async Task<string> GenerateNextCodeAsync()
    {
        var codes = await Set.AsNoTracking().Select(e => e.Code).ToListAsync();
        long max = 0;
        foreach (var c in codes)
            if (c.Length <= 18 && long.TryParse(c, out var n) && n > max) max = n;

        string next;
        do { next = (++max).ToString("D4"); }
        while (codes.Contains(next));
        return next;
    }

    public Task<List<Employee>> SearchAsync(string? search, bool? isActive)
    {
        var q = Set.AsNoTracking().Include(e => e.Branch).AsQueryable();
        if (!string.IsNullOrWhiteSpace(search))
        {
            var s = search.Trim();
            q = q.Where(e => e.Code.Contains(s) || e.NameAr.Contains(s) || (e.NameEn != null && e.NameEn.Contains(s)));
        }
        if (isActive.HasValue) q = q.Where(e => e.IsActive == isActive.Value);
        return q.OrderBy(e => e.Code).ToListAsync();
    }

    public Task<List<Employee>> GetActiveWithComponentsAsync() =>
        Set.Include(e => e.Branch)
           .Include(e => e.Components).ThenInclude(c => c.Component)
           .Where(e => e.IsActive)
           .OrderBy(e => e.Code)
           .ToListAsync();
}

public class PayrollPeriodRepository : GenericRepository<PayrollPeriod>, IPayrollPeriodRepository
{
    public PayrollPeriodRepository(AppDbContext context) : base(context) { }

    public Task<PayrollPeriod?> GetByYearMonthAsync(int year, int month) =>
        Set.FirstOrDefaultAsync(p => p.Year == year && p.Month == month);

    public Task<PayrollPeriod?> GetLatestAsync() =>
        Set.OrderByDescending(p => p.Year).ThenByDescending(p => p.Month).FirstOrDefaultAsync();

    public Task<List<PayrollPeriod>> GetAllDescendingAsync() =>
        Set.AsNoTracking().OrderByDescending(p => p.Year).ThenByDescending(p => p.Month).ToListAsync();
}

public class PayslipRepository : GenericRepository<Payslip>, IPayslipRepository
{
    public PayslipRepository(AppDbContext context) : base(context) { }

    public Task<List<Payslip>> GetByPeriodAsync(int periodId, int? branchId = null)
    {
        var q = Set.AsNoTracking().Include(p => p.Lines).Where(p => p.PeriodId == periodId);
        if (branchId.HasValue) q = q.Where(p => p.Employee.BranchId == branchId.Value);
        return q.OrderBy(p => p.EmployeeCode).ToListAsync();
    }

    public Task<Payslip?> GetWithLinesAsync(int payslipId) =>
        Set.Include(p => p.Lines).Include(p => p.Period).FirstOrDefaultAsync(p => p.Id == payslipId);

    public Task<Payslip?> GetForEmployeeAndPeriodAsync(int employeeId, int periodId) =>
        Set.Include(p => p.Lines).Include(p => p.Period)
           .FirstOrDefaultAsync(p => p.EmployeeId == employeeId && p.PeriodId == periodId);

    public Task<List<Payslip>> GetPublishedForEmployeeAsync(int employeeId) =>
        Set.AsNoTracking().Include(p => p.Period)
           .Where(p => p.EmployeeId == employeeId
                       && (p.Period.Status == PeriodStatus.Approved || p.Period.Status == PeriodStatus.Locked))
           .OrderByDescending(p => p.Period.Year).ThenByDescending(p => p.Period.Month)
           .ToListAsync();

    public Task<bool> AnyForPeriodAsync(int periodId) => Set.AnyAsync(p => p.PeriodId == periodId);

    public Task<List<Payslip>> GetTrackedByPeriodAsync(int periodId) =>
        Set.Include(p => p.Lines).Where(p => p.PeriodId == periodId).OrderBy(p => p.EmployeeCode).ToListAsync();

    public void HardDelete(Payslip payslip) => Set.Remove(payslip);

    public void HardDeleteLines(IEnumerable<PayslipLine> lines) => Context.PayslipLines.RemoveRange(lines);

    public async Task DeleteByPeriodAsync(int periodId)
    {
        // Snapshots are rebuilt on recalculation, so old ones are physically removed (lines cascade).
        var old = await Set.IgnoreQueryFilters().Where(p => p.PeriodId == periodId).ToListAsync();
        Set.RemoveRange(old);
    }
}

public class PayComponentRepository : GenericRepository<PayComponent>, IPayComponentRepository
{
    public PayComponentRepository(AppDbContext context) : base(context) { }

    public Task<List<PayComponent>> GetOrderedAsync() =>
        Set.OrderBy(c => c.DisplayOrder).ThenBy(c => c.Id).ToListAsync();

    public async Task<Dictionary<int, int>> GetUsageCountsAsync()
    {
        var values = await Context.EmployeeComponents.GroupBy(x => x.ComponentId)
            .Select(g => new { Id = g.Key, N = g.Count() }).ToListAsync();
        var inputs = await Context.MonthlyInputs.GroupBy(x => x.ComponentId)
            .Select(g => new { Id = g.Key, N = g.Count() }).ToListAsync();
        var lines = await Context.PayslipLines.Where(x => x.ComponentId != null).GroupBy(x => x.ComponentId!.Value)
            .Select(g => new { Id = g.Key, N = g.Count() }).ToListAsync();

        return values.Concat(inputs).Concat(lines).GroupBy(x => x.Id).ToDictionary(g => g.Key, g => g.Sum(x => x.N));
    }

    public async Task<bool> IsInUseAsync(int componentId) =>
        await Context.EmployeeComponents.AnyAsync(x => x.ComponentId == componentId)
        || await Context.MonthlyInputs.AnyAsync(x => x.ComponentId == componentId)
        || await Context.PayslipLines.AnyAsync(x => x.ComponentId == componentId);
}

public class AuditLogRepository : GenericRepository<AuditLog>, IAuditLogRepository
{
    public AuditLogRepository(AppDbContext context) : base(context) { }

    public async Task<PagedResult<AuditLog>> GetPagedAsync(AuditFilter f)
    {
        var page = Math.Max(f.Page, 1);
        var all = f.PageSize <= 0;                // 0 = every matching entry on one page
        var size = all ? 0 : Math.Clamp(f.PageSize, 1, 200);

        var q = Set.AsNoTracking().AsQueryable();
        if (f.FromUtc.HasValue) q = q.Where(a => a.Timestamp >= f.FromUtc.Value);
        if (f.ToUtc.HasValue) q = q.Where(a => a.Timestamp < f.ToUtc.Value);
        if (!string.IsNullOrWhiteSpace(f.User)) { var u = f.User.Trim(); q = q.Where(a => a.UserName != null && a.UserName.Contains(u)); }
        if (!string.IsNullOrWhiteSpace(f.Action)) q = q.Where(a => a.Action == f.Action);
        if (!string.IsNullOrWhiteSpace(f.Entity)) q = q.Where(a => a.EntityName == f.Entity);
        if (!string.IsNullOrWhiteSpace(f.Text))
        {
            var t = f.Text.Trim();
            q = q.Where(a => (a.EntityId != null && a.EntityId.Contains(t)) || (a.OldValues != null && a.OldValues.Contains(t))
                             || (a.NewValues != null && a.NewValues.Contains(t)));
        }

        var total = await q.CountAsync();
        var ordered = q.OrderByDescending(a => a.Timestamp).ThenByDescending(a => a.Id);
        if (all)
            return new PagedResult<AuditLog> { Items = await ordered.ToListAsync(), TotalCount = total, Page = 1, PageSize = Math.Max(total, 1) };
        var items = await ordered.Skip((page - 1) * size).Take(size).ToListAsync();
        return new PagedResult<AuditLog> { Items = items, TotalCount = total, Page = page, PageSize = size };
    }

    public Task<List<string>> GetActionsAsync() => Set.Select(a => a.Action).Distinct().OrderBy(x => x).ToListAsync();
    public Task<List<string>> GetEntitiesAsync() => Set.Select(a => a.EntityName).Distinct().OrderBy(x => x).ToListAsync();
}
