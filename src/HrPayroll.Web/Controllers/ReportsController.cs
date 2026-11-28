using System.Globalization;
using HrPayroll.BLL.Dtos;
using HrPayroll.BLL.Services;
using HrPayroll.BLL.Services.Interfaces;
using HrPayroll.DAL.Constants;
using HrPayroll.Web.Authorization;
using HrPayroll.Web.ViewModels;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Rendering;
using Microsoft.Extensions.Localization;

namespace HrPayroll.Web.Controllers;

/// <summary>
/// Management reports. Every report can be exported to Excel with ?format=xlsx.
/// The company cost report adds the company contributions (employer cost), so it also needs CompanyShare.View.
/// </summary>
[HasPermission(Permissions.ReportsView)]
public class ReportsController : Controller
{
    private readonly IReportService _reports;
    private readonly IPermissionService _permissions;
    private readonly IStringLocalizer<SharedResource> _t;

    public ReportsController(IReportService reports, IPermissionService permissions, IStringLocalizer<SharedResource> t)
    {
        _reports = reports;
        _permissions = permissions;
        _t = t;
    }

    [HttpGet]
    public async Task<IActionResult> Index() =>
        View(new ReportsIndexViewModel { CanSeeCompanyCost = await _permissions.HasPermissionAsync(User, Permissions.CompanyShareView) });

    [HttpGet]
    public Task<IActionResult> BranchSummary(int? periodId, string? format) =>
        ByMonth(nameof(BranchSummary), periodId, format, _reports.BranchSummaryAsync);

    [HttpGet]
    public async Task<IActionResult> ComponentSummary(int? periodId, string? format)
    {
        var companyShare = await _permissions.HasPermissionAsync(User, Permissions.CompanyShareView);
        return await ByMonth(nameof(ComponentSummary), periodId, format, id => _reports.ComponentSummaryAsync(id, companyShare));
    }

    [HttpGet, HasPermission(Permissions.CompanyShareView)]
    public Task<IActionResult> CompanyCost(int? periodId, string? format) =>
        ByMonth(nameof(CompanyCost), periodId, format, _reports.CompanyCostAsync);

    [HttpGet]
    public async Task<IActionResult> Trend(int? year, string? format)
    {
        var years = await _reports.GetYearsAsync();
        var selected = year ?? years.FirstOrDefault(DateTime.Today.Year);

        var report = await _reports.MonthlyTrendAsync(selected);
        if (format == "xlsx") return Excel(report, $"Trend_{selected}");

        return View("Show", new ReportPageViewModel
        {
            Report = report, Action = nameof(Trend), ByYear = true,
            Options = years.Select(y => new SelectListItem(y.ToString(), y.ToString(), y == selected)).ToList()
        });
    }

    // ---------- helpers ----------

    private async Task<IActionResult> ByMonth(string action, int? periodId, string? format, Func<int, Task<ReportDto?>> build)
    {
        var options = await _reports.GetPeriodOptionsAsync();
        var selected = periodId ?? options.FirstOrDefault()?.PeriodId;

        var report = selected == null ? new ReportDto { Title = new Key("Report." + action) } : await build(selected.Value);
        if (report == null) return NotFound();
        if (format == "xlsx" && selected != null) return Excel(report, $"{action}_{report.Year}-{report.Month:00}");

        return View("Show", new ReportPageViewModel
        {
            Report = report, Action = action, ByYear = false,
            Options = options.Select(o => new SelectListItem($"{_t["Month." + o.Month].Value} {o.Year} ({_t["PStatus." + o.Status].Value})",
                o.PeriodId.ToString(), o.PeriodId == selected)).ToList()
        });
    }

    private IActionResult Excel(ReportDto report, string fileName)
    {
        var bytes = ReportExporter.ToExcel(report,
            (key, arg) => arg == null ? _t[key].Value : _t[key, arg].Value,
            rightToLeft: CultureInfo.CurrentUICulture.TextInfo.IsRightToLeft);
        return File(bytes, "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", fileName + ".xlsx");
    }
}
