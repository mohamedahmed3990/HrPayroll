using HrPayroll.BLL.Dtos;
using HrPayroll.DAL.Common;
using Microsoft.AspNetCore.Mvc.Rendering;

namespace HrPayroll.Web.ViewModels;

public class ReportsIndexViewModel
{
    public bool CanSeeCompanyCost { get; set; }
}

public class ReportPageViewModel
{
    public ReportDto Report { get; set; } = new();
    /// <summary>The controller action that shows this report (also used for the export link).</summary>
    public string Action { get; set; } = string.Empty;
    /// <summary>True for reports chosen by year; false for reports chosen by month.</summary>
    public bool ByYear { get; set; }
    public List<SelectListItem> Options { get; set; } = new();
    public bool HasOptions => Options.Count > 0;
}

public class AuditIndexViewModel
{
    public PagedResult<AuditRowDto> Result { get; set; } = new();
    public AuditQueryDto Query { get; set; } = new();
    public List<SelectListItem> ActionOptions { get; set; } = new();
    public List<SelectListItem> EntityOptions { get; set; } = new();
    public PagerModel Pager { get; set; } = new();
}
