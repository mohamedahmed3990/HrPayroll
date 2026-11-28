using System.Text.RegularExpressions;
using HrPayroll.BLL.Common;
using HrPayroll.BLL.Dtos;
using HrPayroll.BLL.Services.Interfaces;
using HrPayroll.DAL.Entities;
using HrPayroll.DAL.Enums;
using HrPayroll.DAL.Repositories.Interfaces;

namespace HrPayroll.BLL.Services;

/// <summary>
/// Configuration of earnings and deductions. Nothing else in the application hard-codes a component:
/// the employee editor, monthly input, import and payroll all read this table.
/// </summary>
public class PayComponentService : IPayComponentService
{
    private static readonly Regex CodePattern = new(@"^[a-z][a-z0-9_]{1,49}$", RegexOptions.Compiled);

    private readonly IUnitOfWork _uow;
    private readonly IAuditService _audit;

    public PayComponentService(IUnitOfWork uow, IAuditService audit)
    {
        _uow = uow;
        _audit = audit;
    }

    // ---------- queries ----------

    public async Task<List<PayComponentDto>> GetAllAsync()
    {
        var all = await _uow.Components.GetOrderedAsync();
        var usage = await _uow.Components.GetUsageCountsAsync();

        var dtos = all.Select(c => new PayComponentDto
        {
            Id = c.Id, Code = c.Code, Name = NameHelper.Pick(c.NameAr, c.NameEn), NameAr = c.NameAr, NameEn = c.NameEn,
            Kind = c.Kind, Source = c.Source, CalcType = c.CalcType, RatePercent = c.Rate * 100m,
            DisplayOrder = c.DisplayOrder, IsActive = c.IsActive, IsSystem = c.IsSystem,
            UsageCount = usage.GetValueOrDefault(c.Id)
        }).ToList();

        foreach (var group in dtos.GroupBy(d => d.Kind))
        {
            var ordered = group.ToList();
            for (var i = 0; i < ordered.Count; i++)
            {
                ordered[i].CanMoveUp = i > 0;
                ordered[i].CanMoveDown = i < ordered.Count - 1;
            }
        }
        return dtos;
    }

    public async Task<PayComponentFormDto?> GetForEditAsync(int id)
    {
        var c = await _uow.Components.GetByIdAsync(id);
        if (c == null) return null;
        var usage = await _uow.Components.GetUsageCountsAsync();
        return new PayComponentFormDto
        {
            Id = c.Id, Code = c.Code, NameAr = c.NameAr, NameEn = c.NameEn, Kind = c.Kind, Source = c.Source,
            CalcType = c.CalcType, RatePercent = c.Rate * 100m, IsActive = c.IsActive,
            IsSystem = c.IsSystem, UsageCount = usage.GetValueOrDefault(c.Id)
        };
    }

    // ---------- commands ----------

    public async Task<OperationResult<int>> CreateAsync(PayComponentFormDto dto)
    {
        var code = (dto.Code ?? string.Empty).Trim().ToLowerInvariant();
        var all = await _uow.Components.GetOrderedAsync();

        var errors = new List<string>();
        if (!CodePattern.IsMatch(code)) errors.Add("Err_ComponentCodeFormat");
        else if (all.Any(c => c.Code == code)) errors.Add("Err_ComponentCodeExists");
        errors.AddRange(ValidateNames(dto, all, selfId: null));
        errors.AddRange(ValidateKind(dto.Kind, dto.Source));
        errors.AddRange(ValidateCalculation(dto.Source, dto.CalcType, dto.RatePercent, out var calc, out var rate));
        if (errors.Count > 0) return OperationResult<int>.Fail(errors.Distinct().ToArray());

        var comp = new PayComponent
        {
            Code = code, NameAr = dto.NameAr.Trim(), NameEn = dto.NameEn.Trim(), Kind = dto.Kind, Source = dto.Source,
            CalcType = calc, Rate = rate, IsActive = dto.IsActive, IncludedInGross = dto.Kind == ComponentKind.Earning,
            IsSystem = false
        };
        PlaceAtEndOfKind(all, comp);
        await _uow.Components.AddAsync(comp);
        await _uow.CommitAsync();
        await _audit.LogAsync("Create", "PayComponent", comp.Id.ToString(), newValues: Snapshot(comp));
        return OperationResult<int>.Ok(comp.Id);
    }

    public async Task<OperationResult> UpdateAsync(PayComponentFormDto dto)
    {
        var comp = dto.Id == null ? null : await _uow.Components.GetByIdAsync(dto.Id.Value);
        if (comp == null) return OperationResult.Fail("Err_NotFound");

        var all = await _uow.Components.GetOrderedAsync();
        var locked = comp.IsSystem || await _uow.Components.IsInUseAsync(comp.Id);

        // Kind, source and calculation define what existing values mean, so they are frozen once the
        // component is a system one or has data. A tampered post cannot change them either.
        var kind = locked ? comp.Kind : dto.Kind;
        var source = locked ? comp.Source : dto.Source;
        var calcType = locked ? comp.CalcType : dto.CalcType;

        var errors = new List<string>();
        errors.AddRange(ValidateNames(dto, all, comp.Id));
        errors.AddRange(ValidateKind(kind, source));
        errors.AddRange(ValidateCalculation(source, calcType, dto.RatePercent, out var calc, out var rate));
        if (errors.Count > 0) return OperationResult.Fail(errors.Distinct().ToArray());

        var old = Snapshot(comp);
        var kindChanged = comp.Kind != kind;
        comp.NameAr = dto.NameAr.Trim();
        comp.NameEn = dto.NameEn.Trim();
        comp.Kind = kind;
        comp.Source = source;
        comp.CalcType = calc;
        comp.Rate = rate;
        comp.IsActive = dto.IsActive;
        comp.IncludedInGross = kind == ComponentKind.Earning;
        if (kindChanged) PlaceAtEndOfKind(all, comp);

        _uow.Components.Update(comp);
        await _uow.CommitAsync();
        await _audit.LogAsync("Update", "PayComponent", comp.Id.ToString(), old, Snapshot(comp));
        return OperationResult.Ok();
    }

    public async Task<OperationResult> SetActiveAsync(int id, bool active)
    {
        var comp = await _uow.Components.GetByIdAsync(id);
        if (comp == null) return OperationResult.Fail("Err_NotFound");
        if (comp.IsActive == active) return OperationResult.Ok();

        comp.IsActive = active;
        _uow.Components.Update(comp);
        await _uow.CommitAsync();
        await _audit.LogAsync(active ? "Activate" : "Deactivate", "PayComponent", id.ToString(), newValues: new { comp.Code });
        return OperationResult.Ok();
    }

    public async Task<OperationResult> DeleteAsync(int id)
    {
        var comp = await _uow.Components.GetByIdAsync(id);
        if (comp == null) return OperationResult.Fail("Err_NotFound");
        if (comp.IsSystem) return OperationResult.Fail("Err_SystemComponent");
        if (await _uow.Components.IsInUseAsync(id)) return OperationResult.Fail("Err_ComponentInUse");

        var snapshot = Snapshot(comp);
        _uow.Components.Remove(comp);   // soft delete; the code becomes reusable
        await _uow.CommitAsync();
        await _audit.LogAsync("Delete", "PayComponent", id.ToString(), snapshot);
        return OperationResult.Ok();
    }

    public async Task<OperationResult> MoveAsync(int id, bool up)
    {
        var all = await _uow.Components.GetOrderedAsync();
        var list = all.OrderBy(c => c.DisplayOrder).ThenBy(c => c.Id).ToList();
        var index = list.FindIndex(c => c.Id == id);
        if (index < 0) return OperationResult.Fail("Err_NotFound");

        // Nearest neighbour of the same kind in the chosen direction
        var step = up ? -1 : 1;
        var target = index + step;
        while (target >= 0 && target < list.Count && list[target].Kind != list[index].Kind) target += step;
        if (target < 0 || target >= list.Count) return OperationResult.Ok();   // already at the edge

        (list[index], list[target]) = (list[target], list[index]);
        for (var i = 0; i < list.Count; i++) list[i].DisplayOrder = i + 1;     // also repairs any gaps or duplicates

        await _uow.CommitAsync();
        await _audit.LogAsync("Reorder", "PayComponent", id.ToString(), newValues: new { Direction = up ? "up" : "down" });
        return OperationResult.Ok();
    }

    // ---------- helpers ----------

    private static IEnumerable<string> ValidateNames(PayComponentFormDto dto, List<PayComponent> all, int? selfId)
    {
        var ar = dto.NameAr?.Trim() ?? string.Empty;
        var en = dto.NameEn?.Trim() ?? string.Empty;
        if (ar.Length == 0 || en.Length == 0) { yield return "Err_Required"; yield break; }

        // The Excel import matches columns by name, so names must stay unique (after Arabic normalization).
        var arKey = NameHelper.Normalize(ar);
        var enKey = NameHelper.Normalize(en);
        foreach (var c in all.Where(c => c.Id != selfId))
        {
            var cAr = NameHelper.Normalize(c.NameAr);
            var cEn = NameHelper.Normalize(c.NameEn);
            if (cAr == arKey || cEn == arKey || cAr == enKey || cEn == enKey)
            {
                yield return "Err_ComponentNameExists";
                yield break;
            }
        }
    }

    /// <summary>A company contribution is always derived from the insured salary, never entered per employee or per month.</summary>
    private static IEnumerable<string> ValidateKind(ComponentKind kind, ComponentSource source)
    {
        if (!Enum.IsDefined(kind)) yield return "Err_Required";
        else if (kind == ComponentKind.CompanyContribution && source != ComponentSource.Calculated)
            yield return "Err_CompanyContributionCalculated";
    }

    /// <summary>Calculated components need a calculation and a rate (entered as a percentage); others have neither.</summary>
    private static IEnumerable<string> ValidateCalculation(ComponentSource source, CalcType calcType, decimal ratePercent,
        out CalcType calc, out decimal rate)
    {
        var errors = new List<string>();
        calc = CalcType.None;
        rate = 0m;

        if (source == ComponentSource.Calculated)
        {
            if (calcType != CalcType.PercentOfInsuredSalary) errors.Add("Err_CalcRequired");
            else calc = calcType;

            if (ratePercent <= 0 || ratePercent > 100) errors.Add("Err_RateInvalid");
            else rate = Math.Round(ratePercent / 100m, 4);
        }
        return errors;
    }

    /// <summary>Puts the component after the last component of its kind and renumbers everything 1..n.</summary>
    private static void PlaceAtEndOfKind(List<PayComponent> all, PayComponent comp)
    {
        var others = all.Where(c => !ReferenceEquals(c, comp) && (comp.Id == 0 || c.Id != comp.Id))
                        .OrderBy(c => c.DisplayOrder).ThenBy(c => c.Id).ToList();
        var last = others.FindLastIndex(c => c.Kind == comp.Kind);
        others.Insert(last >= 0 ? last + 1 : others.Count, comp);
        for (var i = 0; i < others.Count; i++) others[i].DisplayOrder = i + 1;
    }

    private static object Snapshot(PayComponent c) =>
        new { c.Code, c.NameAr, c.NameEn, Kind = c.Kind.ToString(), Source = c.Source.ToString(),
              CalcType = c.CalcType.ToString(), RatePercent = c.Rate * 100m, c.DisplayOrder, c.IsActive };
}
