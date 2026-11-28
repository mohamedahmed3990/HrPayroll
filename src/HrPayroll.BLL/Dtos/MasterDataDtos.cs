using HrPayroll.DAL.Enums;

namespace HrPayroll.BLL.Dtos;

// ---------- Branches ----------
public class BranchDto
{
    public int Id { get; set; }
    public string NameAr { get; set; } = string.Empty;
    public string? NameEn { get; set; }
    public string Name { get; set; } = string.Empty;
    public bool IsActive { get; set; } = true;
    public int EmployeeCount { get; set; }
}

public class BranchFormDto
{
    public int? Id { get; set; }
    public string NameAr { get; set; } = string.Empty;
    public string? NameEn { get; set; }
    public bool IsActive { get; set; } = true;
}

public class OptionDto
{
    public int Id { get; set; }
    public string Text { get; set; } = string.Empty;
}

// ---------- Employees ----------
public class EmployeeFilterDto
{
    public string? Search { get; set; }
    public int? BranchId { get; set; }
    public bool? IsActive { get; set; }
    public int Page { get; set; } = 1;
    public int PageSize { get; set; } = 20;
}

public class EmployeeListItemDto
{
    public int Id { get; set; }
    public string Code { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string BranchName { get; set; } = string.Empty;
    public DateTime HireDate { get; set; }
    public decimal InsuredSalary { get; set; }
    public bool IsActive { get; set; }
    public bool HasLogin { get; set; }
}

public class EmployeeFormDto
{
    public int? Id { get; set; }
    public string Code { get; set; } = string.Empty;
    public string NameAr { get; set; } = string.Empty;
    public string? NameEn { get; set; }
    public int BranchId { get; set; }
    public DateTime HireDate { get; set; } = DateTime.Today;
    public decimal InsuredSalary { get; set; }
    public bool IsActive { get; set; } = true;
}

/// <summary>Value of one fixed pay component for an employee on a given date.</summary>
public class ComponentValueDto
{
    public int ComponentId { get; set; }
    public string Code { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public ComponentKind Kind { get; set; }
    public decimal Amount { get; set; }
    /// <summary>Start date of the value in effect; null when no value has ever been set.</summary>
    public DateTime? EffectiveFrom { get; set; }
}

public class ComponentHistoryRowDto
{
    public string ComponentName { get; set; } = string.Empty;
    public ComponentKind Kind { get; set; }
    public decimal Amount { get; set; }
    public DateTime EffectiveFrom { get; set; }
    public DateTime? EffectiveTo { get; set; }
    public string? ChangedBy { get; set; }
    public DateTime ChangedAt { get; set; }
}

public class EmployeeDetailsDto
{
    public EmployeeFormDto Employee { get; set; } = new();
    public string BranchName { get; set; } = string.Empty;
    public string DisplayName { get; set; } = string.Empty;
    public bool HasLogin { get; set; }
    public List<ComponentValueDto> Components { get; set; } = new();
    public List<ComponentHistoryRowDto> History { get; set; } = new();
}

// ---------- Company share (admin only) ----------
public class CompanyShareRowDto
{
    public int EmployeeId { get; set; }
    public string Code { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string BranchName { get; set; } = string.Empty;
    public decimal SocialInsShare { get; set; }
    public decimal MedicalInsShare { get; set; }
    public DateTime? EffectiveFrom { get; set; }
}

public class CompanyShareHistoryDto
{
    public DateTime EffectiveFrom { get; set; }
    public decimal SocialInsShare { get; set; }
    public decimal MedicalInsShare { get; set; }
    public string? ChangedBy { get; set; }
}

public class CompanyShareEditDto
{
    public int EmployeeId { get; set; }
    public string Code { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public decimal SocialInsShare { get; set; }
    public decimal MedicalInsShare { get; set; }
    public List<CompanyShareHistoryDto> History { get; set; } = new();
}

// ---------- Excel import ----------
public class ImportOptionsDto
{
    /// <summary>Date from which the imported fixed components apply.</summary>
    public DateTime EffectiveFrom { get; set; } = DateTime.Today;
    /// <summary>When false, employees that already exist are left untouched and reported as skipped.</summary>
    public bool UpdateExisting { get; set; }
    public bool IncludeCompanyShare { get; set; }
    /// <summary>Validate and report without saving anything.</summary>
    public bool DryRun { get; set; } = true;
}

public class ImportMessageDto
{
    public int Row { get; set; }
    public bool IsError { get; set; }
    /// <summary>Resource key (Imp_...) the UI localizes.</summary>
    public string Key { get; set; } = string.Empty;
    public string? Arg { get; set; }
}

public class ImportReportDto
{
    public bool DryRun { get; set; }
    public bool FileUnreadable { get; set; }
    public int Created { get; set; }
    public int Updated { get; set; }
    public int Skipped { get; set; }
    public int ComponentValues { get; set; }
    public int ShareRows { get; set; }
    public List<ImportMessageDto> Messages { get; set; } = new();
    public int ErrorCount => Messages.Count(m => m.IsError);
}
