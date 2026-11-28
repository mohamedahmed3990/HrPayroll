using HrPayroll.DAL.Enums;

namespace HrPayroll.BLL.Dtos;

public class PayComponentDto
{
    public int Id { get; set; }
    public string Code { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string NameAr { get; set; } = string.Empty;
    public string NameEn { get; set; } = string.Empty;
    public ComponentKind Kind { get; set; }
    public ComponentSource Source { get; set; }
    public CalcType CalcType { get; set; }
    /// <summary>The rate as a percentage (11 means 11 percent). Only meaningful for calculated components.</summary>
    public decimal RatePercent { get; set; }
    public int DisplayOrder { get; set; }
    public bool IsActive { get; set; }
    public bool IsSystem { get; set; }
    /// <summary>Employee values, monthly inputs and payslip lines that refer to this component.</summary>
    public int UsageCount { get; set; }
    public bool CanDelete => !IsSystem && UsageCount == 0;
    public bool CanMoveUp { get; set; }
    public bool CanMoveDown { get; set; }
}

public class PayComponentFormDto
{
    public int? Id { get; set; }
    public string Code { get; set; } = string.Empty;
    public string NameAr { get; set; } = string.Empty;
    public string NameEn { get; set; } = string.Empty;
    public ComponentKind Kind { get; set; } = ComponentKind.Earning;
    public ComponentSource Source { get; set; } = ComponentSource.Fixed;
    public CalcType CalcType { get; set; } = CalcType.None;
    public decimal RatePercent { get; set; }
    public bool IsActive { get; set; } = true;

    // Read-only facts used by the form (ignored on save)
    public bool IsSystem { get; set; }
    public int UsageCount { get; set; }
    /// <summary>Kind, source and calculation cannot change for system components or ones already in use.</summary>
    public bool TypeLocked => IsSystem || UsageCount > 0;
}
