using System.ComponentModel.DataAnnotations;
using HrPayroll.BLL.Dtos;
using HrPayroll.DAL.Common;
using Microsoft.AspNetCore.Mvc.Rendering;

namespace HrPayroll.Web.ViewModels;

public class PagerModel
{
    public int Page { get; set; }
    public int TotalPages { get; set; }
    public int TotalCount { get; set; }
    public string Action { get; set; } = "Index";
    /// <summary>Current filters, carried into every page link.</summary>
    public Dictionary<string, string> Route { get; set; } = new();
}

// ---------- Branches ----------
public class BranchFormViewModel
{
    public int? Id { get; set; }

    [Required(ErrorMessage = "Err_Required"), StringLength(150)]
    [Display(Name = "NameAr")]
    public string NameAr { get; set; } = string.Empty;

    [StringLength(150)]
    [Display(Name = "NameEn")]
    public string? NameEn { get; set; }

    [Display(Name = "Active")]
    public bool IsActive { get; set; } = true;

    public BranchFormDto ToDto() => new() { Id = Id, NameAr = NameAr, NameEn = NameEn, IsActive = IsActive };
}

// ---------- Employees ----------
public class EmployeeIndexViewModel
{
    public PagedResult<EmployeeListItemDto> Result { get; set; } = new();
    public string? Search { get; set; }
    public int? BranchId { get; set; }
    /// <summary>"active" (default), "inactive" or "all".</summary>
    public string Status { get; set; } = "active";
    public List<SelectListItem> BranchOptions { get; set; } = new();
    public bool CanEdit { get; set; }
    public PagerModel Pager { get; set; } = new();
}

public class EmployeeFormViewModel
{
    public int? Id { get; set; }
    public bool IsCreate => Id == null;

    [Required(ErrorMessage = "Err_Required"), StringLength(20)]
    [Display(Name = "Code")]
    public string Code { get; set; } = string.Empty;

    [Required(ErrorMessage = "Err_Required"), StringLength(200)]
    [Display(Name = "NameAr")]
    public string NameAr { get; set; } = string.Empty;

    [StringLength(200)]
    [Display(Name = "NameEn")]
    public string? NameEn { get; set; }

    [Required(ErrorMessage = "Err_Required")]
    [Display(Name = "Branch")]
    public int? BranchId { get; set; }

    [Required(ErrorMessage = "Err_Required"), DataType(DataType.Date)]
    [Display(Name = "HireDate")]
    public DateTime? HireDate { get; set; } = DateTime.Today;

    [Required(ErrorMessage = "Err_Required"), Range(0, 100000000, ErrorMessage = "Err_NegativeAmount")]
    [Display(Name = "InsuredSalary")]
    public decimal? InsuredSalary { get; set; }

    [Display(Name = "Active")]
    public bool IsActive { get; set; } = true;

    public List<SelectListItem> BranchOptions { get; set; } = new();

    public EmployeeFormDto ToDto() => new()
    {
        Id = Id, Code = Code, NameAr = NameAr, NameEn = NameEn, BranchId = BranchId ?? 0,
        HireDate = HireDate ?? DateTime.Today, InsuredSalary = InsuredSalary ?? 0m, IsActive = IsActive
    };

    public static EmployeeFormViewModel From(EmployeeFormDto d) => new()
    {
        Id = d.Id, Code = d.Code, NameAr = d.NameAr, NameEn = d.NameEn, BranchId = d.BranchId,
        HireDate = d.HireDate, InsuredSalary = d.InsuredSalary, IsActive = d.IsActive
    };
}

public class EmployeeDetailsViewModel
{
    public EmployeeDetailsDto Dto { get; set; } = new();
    public bool CanEdit { get; set; }
    public bool CanEditComponents { get; set; }
    public DateTime EffectiveFrom { get; set; } = DateTime.Today;
}

public class ComponentAmountInput
{
    public int ComponentId { get; set; }
    public decimal? Amount { get; set; }
}

public class SaveComponentsViewModel
{
    public int Id { get; set; }
    public DateTime? EffectiveFrom { get; set; }
    public List<ComponentAmountInput> Amounts { get; set; } = new();
}

// ---------- Pay components ----------
public class PayComponentFormViewModel
{
    public int? Id { get; set; }
    public bool IsCreate => Id == null;

    [Required(ErrorMessage = "Err_Required"), StringLength(50)]
    [Display(Name = "ComponentCode")]
    public string Code { get; set; } = string.Empty;

    [Required(ErrorMessage = "Err_Required"), StringLength(150)]
    [Display(Name = "NameAr")]
    public string NameAr { get; set; } = string.Empty;

    [Required(ErrorMessage = "Err_Required"), StringLength(150)]
    [Display(Name = "NameEn")]
    public string NameEn { get; set; } = string.Empty;

    [Display(Name = "Kind")]
    public HrPayroll.DAL.Enums.ComponentKind Kind { get; set; } = HrPayroll.DAL.Enums.ComponentKind.Earning;

    [Display(Name = "Source")]
    public HrPayroll.DAL.Enums.ComponentSource Source { get; set; } = HrPayroll.DAL.Enums.ComponentSource.Fixed;

    [Display(Name = "Calculation")]
    public HrPayroll.DAL.Enums.CalcType CalcType { get; set; } = HrPayroll.DAL.Enums.CalcType.PercentOfInsuredSalary;

    [Range(0, 100, ErrorMessage = "Err_RateInvalid")]
    [Display(Name = "RatePercent")]
    public decimal? RatePercent { get; set; }

    [Display(Name = "Active")]
    public bool IsActive { get; set; } = true;

    public bool IsSystem { get; set; }
    public int UsageCount { get; set; }
    public bool TypeLocked => IsSystem || UsageCount > 0;

    public List<SelectListItem> KindOptions { get; set; } = new();
    public List<SelectListItem> SourceOptions { get; set; } = new();
    public List<SelectListItem> CalcOptions { get; set; } = new();

    public PayComponentFormDto ToDto() => new()
    {
        Id = Id, Code = Code, NameAr = NameAr, NameEn = NameEn, Kind = Kind, Source = Source,
        CalcType = CalcType, RatePercent = RatePercent ?? 0m, IsActive = IsActive
    };

    public static PayComponentFormViewModel From(PayComponentFormDto d) => new()
    {
        Id = d.Id, Code = d.Code, NameAr = d.NameAr, NameEn = d.NameEn, Kind = d.Kind, Source = d.Source,
        CalcType = d.CalcType == HrPayroll.DAL.Enums.CalcType.None ? HrPayroll.DAL.Enums.CalcType.PercentOfInsuredSalary : d.CalcType,
        RatePercent = d.RatePercent == 0 ? null : d.RatePercent, IsActive = d.IsActive,
        IsSystem = d.IsSystem, UsageCount = d.UsageCount
    };
}

// ---------- Company share ----------
public class CompanyShareIndexViewModel
{
    public List<CompanyShareRowDto> Rows { get; set; } = new();
    public string? Search { get; set; }
    public bool CanEdit { get; set; }
}

public class CompanyShareFormViewModel
{
    public int EmployeeId { get; set; }
    public string Code { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public bool CanEdit { get; set; }

    [Required(ErrorMessage = "Err_Required"), DataType(DataType.Date)]
    [Display(Name = "EffectiveFrom")]
    public DateTime? EffectiveFrom { get; set; } = DateTime.Today;

    [Required(ErrorMessage = "Err_Required"), Range(0, 100000000, ErrorMessage = "Err_NegativeAmount")]
    [Display(Name = "SocialInsShare")]
    public decimal? SocialInsShare { get; set; }

    [Required(ErrorMessage = "Err_Required"), Range(0, 100000000, ErrorMessage = "Err_NegativeAmount")]
    [Display(Name = "MedicalInsShare")]
    public decimal? MedicalInsShare { get; set; }

    public List<CompanyShareHistoryDto> History { get; set; } = new();
}

// ---------- Import ----------
public class ImportViewModel
{
    [Display(Name = "EffectiveFrom")]
    [DataType(DataType.Date)]
    public DateTime? EffectiveFrom { get; set; } = DateTime.Today;

    [Display(Name = "UpdateExisting")]
    public bool UpdateExisting { get; set; }

    [Display(Name = "ImportCompanyShare")]
    public bool IncludeCompanyShare { get; set; }

    public bool CanIncludeShare { get; set; }
    public ImportReportDto? Report { get; set; }
}
