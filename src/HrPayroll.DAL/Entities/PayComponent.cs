using HrPayroll.DAL.Enums;

namespace HrPayroll.DAL.Entities;

/// <summary>A configurable earning or deduction. Adding one needs no code change.</summary>
public class PayComponent : BaseEntity
{
    public string Code { get; set; } = string.Empty;
    public string NameAr { get; set; } = string.Empty;
    public string NameEn { get; set; } = string.Empty;
    public ComponentKind Kind { get; set; }
    public ComponentSource Source { get; set; }
    public CalcType CalcType { get; set; } = CalcType.None;
    /// <summary>Used by CalcType.PercentOfInsuredSalary, e.g. 0.11 for 11 percent.</summary>
    public decimal Rate { get; set; }
    public int DisplayOrder { get; set; }
    public bool IsActive { get; set; } = true;
    public bool IncludedInGross { get; set; } = true;
    /// <summary>Seeded components that the payroll engine relies on cannot be deleted.</summary>
    public bool IsSystem { get; set; }
}
