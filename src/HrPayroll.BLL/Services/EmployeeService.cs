using System.Text.RegularExpressions;
using HrPayroll.BLL.Common;
using HrPayroll.BLL.Dtos;
using HrPayroll.BLL.Payroll;
using HrPayroll.BLL.Services.Interfaces;
using HrPayroll.DAL.Common;
using HrPayroll.DAL.Entities;
using HrPayroll.DAL.Enums;
using HrPayroll.DAL.Repositories.Interfaces;

namespace HrPayroll.BLL.Services;

public class EmployeeService : IEmployeeService
{
    private static readonly Regex CodePattern = new(@"^[A-Za-z0-9_\-]{1,20}$", RegexOptions.Compiled);
    // Account number or IBAN: latin letters, digits, spaces and dashes. At most 34 letters/digits (the longest IBAN);
    // the separators people type between groups do not count, and the whole text fits the 50-character column.
    private static readonly Regex AccountPattern = new(@"^(?=.{1,50}$)[A-Za-z0-9 \-]+$", RegexOptions.Compiled);
    private static bool IsValidAccount(string s) => AccountPattern.IsMatch(s) && s.Count(char.IsLetterOrDigit) is >= 1 and <= 34;

    private readonly IUnitOfWork _uow;
    private readonly IAuditService _audit;
    private readonly IUserService? _users;

    // IUserService is optional so the service can be built in isolation (tests); the application always supplies it.
    public EmployeeService(IUnitOfWork uow, IAuditService audit, IUserService? users = null)
    {
        _uow = uow;
        _audit = audit;
        _users = users;
    }

    /// <summary>
    /// A deactivated employee must not keep a working login (they could otherwise still read their old payslips).
    /// Re-activating the employee does NOT switch the login back on: that is a deliberate step on the Users screen.
    /// The last active administrator is never locked out; in that case the login stays on.
    /// </summary>
    private async Task DisableLoginIfAnyAsync(Employee emp)
    {
        if (emp.UserId != null && _users != null)
            await _users.DisableLoginAsync(emp.UserId, "Employee deactivated: " + emp.Code);
    }

    // ---------- queries ----------

    public async Task<PagedResult<EmployeeListItemDto>> GetPagedAsync(EmployeeFilterDto f)
    {
        var page = await _uow.Employees.GetPagedAsync(f.Search, f.BranchId, f.IsActive, f.Page, f.PageSize);
        return new PagedResult<EmployeeListItemDto>
        {
            TotalCount = page.TotalCount, Page = page.Page, PageSize = page.PageSize,
            Items = page.Items.Select(e => new EmployeeListItemDto
            {
                Id = e.Id, Code = e.Code, Name = NameHelper.Pick(e.NameAr, e.NameEn),
                BranchName = NameHelper.Pick(e.Branch.NameAr, e.Branch.NameEn),
                HireDate = e.HireDate, InsuredSalary = e.InsuredSalary, AccountNumber = e.AccountNumber, IsActive = e.IsActive,
                HasLogin = e.UserId != null
            }).ToList()
        };
    }

    public async Task<EmployeeFormDto?> GetForEditAsync(int id)
    {
        var e = await _uow.Employees.GetByIdAsync(id);
        return e == null ? null : ToForm(e);
    }

    public async Task<EmployeeDetailsDto?> GetDetailsAsync(int id, DateTime? asOf = null)
    {
        var emp = await _uow.Employees.GetWithComponentsAsync(id);
        if (emp == null) return null;
        var date = (asOf ?? DateTime.Today).Date;

        var defs = (await _uow.Repository<PayComponent>().FindAsync(c => c.Source == ComponentSource.Fixed && c.IsActive))
                   .OrderBy(c => c.DisplayOrder).ToList();

        var components = defs.Select(d =>
        {
            var rows = emp.Components.Where(r => r.ComponentId == d.Id).ToList();
            var current = ComponentHistory.InEffect(rows, date);
            var next = ComponentHistory.NextAfter(rows, date);
            return new ComponentValueDto
            {
                ComponentId = d.Id, Code = d.Code, Name = NameHelper.Pick(d.NameAr, d.NameEn), Kind = d.Kind,
                Amount = current?.Amount ?? 0m, EffectiveFrom = current?.EffectiveFrom, EffectiveTo = current?.EffectiveTo,
                NextAmount = next?.Amount, NextEffectiveFrom = next?.EffectiveFrom
            };
        }).ToList();

        var history = emp.Components
            .OrderBy(r => r.Component.DisplayOrder).ThenByDescending(r => r.EffectiveFrom)
            .Select(r => new ComponentHistoryRowDto
            {
                ComponentName = NameHelper.Pick(r.Component.NameAr, r.Component.NameEn), Kind = r.Component.Kind,
                Amount = r.Amount, EffectiveFrom = r.EffectiveFrom, EffectiveTo = r.EffectiveTo,
                Timing = ComponentHistory.TimingOf(r, date),
                ChangedBy = r.UpdatedBy ?? r.CreatedBy, ChangedAt = r.UpdatedAt ?? r.CreatedAt
            }).ToList();

        return new EmployeeDetailsDto
        {
            Employee = ToForm(emp),
            BranchName = NameHelper.Pick(emp.Branch.NameAr, emp.Branch.NameEn),
            DisplayName = NameHelper.Pick(emp.NameAr, emp.NameEn),
            HasLogin = emp.UserId != null,
            Components = components,
            History = history
        };
    }

    // ---------- commands ----------

    public async Task<OperationResult<int>> CreateAsync(EmployeeFormDto dto)
    {
        var code = dto.Code?.Trim() ?? string.Empty;
        if (code.Length == 0) code = await _uow.Employees.GenerateNextCodeAsync();   // auto-generated when left blank
        var check = await ValidateAsync(dto, code, existing: null);
        if (!check.Succeeded) return OperationResult<int>.Fail(check.Errors.ToArray());

        var emp = new Employee
        {
            Code = code, NameAr = dto.NameAr.Trim(), NameEn = Clean(dto.NameEn), BranchId = dto.BranchId,
            HireDate = dto.HireDate.Date, InsuredSalary = Math.Round(dto.InsuredSalary, 2),
            AccountNumber = CleanAccount(dto.AccountNumber), IsActive = dto.IsActive
        };
        await _uow.Employees.AddAsync(emp);
        await _uow.CommitAsync();
        await _audit.LogAsync("Create", "Employee", emp.Id.ToString(), newValues: Snapshot(emp));
        return OperationResult<int>.Ok(emp.Id);
    }

    public async Task<OperationResult> UpdateAsync(EmployeeFormDto dto)
    {
        var emp = dto.Id == null ? null : await _uow.Employees.GetByIdAsync(dto.Id.Value);
        if (emp == null) return OperationResult.Fail("Err_NotFound");

        var check = await ValidateAsync(dto, emp.Code, existing: emp);   // the code never changes
        if (!check.Succeeded) return check;

        var old = Snapshot(emp);
        var wasActive = emp.IsActive;
        emp.NameAr = dto.NameAr.Trim();
        emp.NameEn = Clean(dto.NameEn);
        emp.BranchId = dto.BranchId;
        emp.HireDate = dto.HireDate.Date;
        emp.InsuredSalary = Math.Round(dto.InsuredSalary, 2);
        emp.AccountNumber = CleanAccount(dto.AccountNumber);
        emp.IsActive = dto.IsActive;
        _uow.Employees.Update(emp);
        await _uow.CommitAsync();
        await _audit.LogAsync("Update", "Employee", emp.Id.ToString(), old, Snapshot(emp));
        if (wasActive && !emp.IsActive) await DisableLoginIfAnyAsync(emp);
        return OperationResult.Ok();
    }

    public async Task<OperationResult> SetActiveAsync(int id, bool active)
    {
        var emp = await _uow.Employees.GetByIdAsync(id);
        if (emp == null) return OperationResult.Fail("Err_NotFound");
        if (emp.IsActive == active) return OperationResult.Ok();

        emp.IsActive = active;
        _uow.Employees.Update(emp);
        await _uow.CommitAsync();
        await _audit.LogAsync(active ? "Activate" : "Deactivate", "Employee", id.ToString());
        if (!active) await DisableLoginIfAnyAsync(emp);
        return OperationResult.Ok();
    }

    public async Task<OperationResult> DeleteAsync(int id)
    {
        var emp = await _uow.Employees.GetByIdAsync(id);
        if (emp == null) return OperationResult.Fail("Err_NotFound");

        var hasPayroll = await _uow.Repository<Payslip>().AnyAsync(p => p.EmployeeId == id)
                         || await _uow.Repository<MonthlyInput>().AnyAsync(m => m.EmployeeId == id);
        if (hasPayroll) return OperationResult.Fail("Err_EmployeeHasPayroll");

        var snapshot = Snapshot(emp);
        emp.UserId = null;                       // frees the login so it can be linked to someone else
        _uow.Employees.Remove(emp);              // soft delete; the code becomes reusable
        await _uow.CommitAsync();
        await _audit.LogAsync("Delete", "Employee", id.ToString(), snapshot);
        return OperationResult.Ok();
    }

    /// <summary>
    /// Records the posted fixed pay values from <paramref name="effectiveFrom"/> onward. Returns the values that were
    /// recorded, each with the date range it now covers (an empty list when nothing changed).
    /// A change that would apply to an approved or locked month is refused, and then nothing is saved.
    /// </summary>
    public async Task<OperationResult<List<SavedComponentValueDto>>> SaveComponentsAsync(int employeeId, DateTime effectiveFrom, Dictionary<int, decimal> amounts)
    {
        static OperationResult<List<SavedComponentValueDto>> Fail(string key) => OperationResult<List<SavedComponentValueDto>>.Fail(key);

        if (effectiveFrom == default) return Fail("Err_DateRequired");
        effectiveFrom = effectiveFrom.Date;
        var emp = await _uow.Employees.GetWithComponentsAsync(employeeId);
        if (emp == null) return Fail("Err_NotFound");

        var defs = (await _uow.Repository<PayComponent>().FindAsync(c => c.Source == ComponentSource.Fixed && c.IsActive))
                   .ToDictionary(c => c.Id);

        foreach (var (componentId, amount) in amounts)
        {
            if (!defs.ContainsKey(componentId)) return Fail("Err_ComponentInvalid");
            if (amount < 0) return Fail("Err_NegativeAmount");
        }

        // Checked before anything is touched. Re-posting unchanged values with an old date is harmless and allowed.
        var closedThrough = PayrollRules.ClosedThrough(await _uow.Periods.GetAllAsync());
        if (effectiveFrom <= closedThrough
            && amounts.Any(a => ComponentHistory.WouldChange(emp.Components.Where(r => r.ComponentId == a.Key), effectiveFrom, Math.Round(a.Value, 2))))
            return Fail("Err_PayDateInClosedMonth");

        var changes = new List<object>();
        var saved = new List<SavedComponentValueDto>();
        foreach (var (componentId, rawAmount) in amounts)
        {
            var amount = Math.Round(rawAmount, 2);
            var rows = emp.Components.Where(r => r.ComponentId == componentId).ToList();
            var before = ComponentHistory.InEffect(rows, effectiveFrom)?.Amount ?? 0m;

            var (changed, added) = ComponentHistory.Apply(rows, effectiveFrom, amount);
            if (!changed) continue;

            if (added != null)
            {
                added.EmployeeId = emp.Id;
                added.ComponentId = componentId;
                await _uow.Repository<EmployeeComponent>().AddAsync(added);
            }
            var range = ComponentHistory.InEffect(rows, effectiveFrom)!;   // the row this save wrote
            var def = defs[componentId];
            changes.Add(new { Component = def.Code, From = before, To = amount, Until = range.EffectiveTo?.ToString("yyyy-MM-dd") });
            saved.Add(new SavedComponentValueDto
            {
                Name = NameHelper.Pick(def.NameAr, def.NameEn), Amount = amount,
                EffectiveFrom = range.EffectiveFrom, EffectiveTo = range.EffectiveTo
            });
        }

        if (changes.Count == 0) return OperationResult<List<SavedComponentValueDto>>.Ok(saved);

        await _uow.CommitAsync();
        await _audit.LogAsync("UpdateComponents", "Employee", emp.Id.ToString(),
            newValues: new { EffectiveFrom = effectiveFrom.ToString("yyyy-MM-dd"), Changes = changes });
        return OperationResult<List<SavedComponentValueDto>>.Ok(saved);
    }

    // ---------- helpers ----------

    private async Task<OperationResult> ValidateAsync(EmployeeFormDto dto, string code, Employee? existing)
    {
        var errors = new List<string>();

        if (existing == null)
        {
            if (!CodePattern.IsMatch(code)) errors.Add("Err_CodeFormat");
            else if (await _uow.Employees.CodeExistsAsync(code)) errors.Add("Err_CodeExists");
        }

        if (string.IsNullOrWhiteSpace(dto.NameAr)) errors.Add("Err_Required");
        if (dto.InsuredSalary < 0) errors.Add("Err_NegativeAmount");
        var account = CleanAccount(dto.AccountNumber);
        if (account != null && !IsValidAccount(account)) errors.Add("Err_AccountNumberFormat");
        else if (account != null && await _uow.Employees.AccountNumberExistsAsync(account, existing?.Id)) errors.Add("Err_AccountNumberExists");
        if (dto.HireDate.Year < 1950 || dto.HireDate.Date > DateTime.Today.AddYears(1)) errors.Add("Err_HireDate");

        var branch = await _uow.Repository<Branch>().GetByIdAsync(dto.BranchId);
        if (branch == null || (!branch.IsActive && branch.Id != existing?.BranchId)) errors.Add("Err_BranchInvalid");

        return errors.Count == 0 ? OperationResult.Ok() : OperationResult.Fail(errors.Distinct().ToArray());
    }

    private static EmployeeFormDto ToForm(Employee e) => new()
    {
        Id = e.Id, Code = e.Code, NameAr = e.NameAr, NameEn = e.NameEn, BranchId = e.BranchId,
        HireDate = e.HireDate, InsuredSalary = e.InsuredSalary, AccountNumber = e.AccountNumber, IsActive = e.IsActive
    };

    private static object Snapshot(Employee e) =>
        new { e.Code, e.NameAr, e.NameEn, e.BranchId, HireDate = e.HireDate.ToString("yyyy-MM-dd"), e.InsuredSalary, e.AccountNumber, e.IsActive };

    private static string? Clean(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();

    /// <summary>Trimmed, with runs of spaces collapsed to one; blank means no account number.</summary>
    private static string? CleanAccount(string? s) => Clean(s) is { } t ? Regex.Replace(t, @"\s+", " ") : null;
}
