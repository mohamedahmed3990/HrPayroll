using System.ComponentModel.DataAnnotations;
using HrPayroll.BLL.Dtos;
using Microsoft.AspNetCore.Mvc.Rendering;

namespace HrPayroll.Web.ViewModels;

public class MonthlyIndexViewModel
{
    public List<PeriodListItemDto> Periods { get; set; } = new();
    public bool CanEdit { get; set; }
    /// <summary>Suggested month for the "open month" box: the month after the latest one, or the current month.</summary>
    public int SuggestedYear { get; set; }
    public int SuggestedMonth { get; set; }
}

public class MonthlyGridViewModel
{
    public MonthlyGridDto Grid { get; set; } = new();
    public List<SelectListItem> BranchOptions { get; set; } = new();
    public int? BranchId { get; set; }
    public string? Search { get; set; }
    public bool CanEdit { get; set; }
}

public class MonthlyImportViewModel
{
    public PeriodDto Period { get; set; } = new();

    [Display(Name = "OverwriteExisting")]
    public bool OverwriteExisting { get; set; } = true;

    public MonthlyImportReportDto? Report { get; set; }
}
