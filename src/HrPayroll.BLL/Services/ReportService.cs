using HrPayroll.BLL.Common;
using HrPayroll.BLL.Dtos;
using HrPayroll.BLL.Payroll;
using HrPayroll.BLL.Services.Interfaces;
using HrPayroll.DAL.Entities;
using HrPayroll.DAL.Enums;
using HrPayroll.DAL.Repositories.Interfaces;

namespace HrPayroll.BLL.Services;

public class ReportService : IReportService
{
    private readonly IUnitOfWork _uow;

    public ReportService(IUnitOfWork uow) => _uow = uow;

    // ---------- selectors ----------

    public async Task<List<ReportPeriodOption>> GetPeriodOptionsAsync()
    {
        var withSlips = (await _uow.Repository<Payslip>().GetAllAsync()).Select(p => p.PeriodId).ToHashSet();
        return (await _uow.Periods.GetAllDescendingAsync()).Where(p => withSlips.Contains(p.Id))
            .Select(p => new ReportPeriodOption { PeriodId = p.Id, Year = p.Year, Month = p.Month, Status = p.Status }).ToList();
    }

    public async Task<List<int>> GetYearsAsync() =>
        (await GetPeriodOptionsAsync()).Select(p => p.Year).Distinct().OrderByDescending(y => y).ToList();

    // ---------- reports ----------

    public async Task<ReportDto?> BranchSummaryAsync(int periodId)
    {
        var (report, slips) = await StartAsync(periodId, "Report.BranchSummary");
        if (report == null) return null;

        var section = new ReportSection
        {
            Columns = Columns(("Branch", false), ("Employees", true), ("Gross", true), ("TotalDeductions", true), ("Net", true), ("AvgNet", true))
        };
        foreach (var g in slips.GroupBy(s => s.BranchNameAr).OrderBy(g => g.Key))
        {
            var first = g.First();
            section.Rows.Add(Row(NameHelper.Pick(first.BranchNameAr, first.BranchNameEn), g.Count(),
                g.Sum(s => s.Gross), g.Sum(s => s.TotalDeductions), g.Sum(s => s.Net), Avg(g.Sum(s => s.Net), g.Count())));
        }
        if (slips.Count > 0)
            section.Rows.Add(Total(new Key("Total"), slips.Count, slips.Sum(s => s.Gross), slips.Sum(s => s.TotalDeductions),
                slips.Sum(s => s.Net), Avg(slips.Sum(s => s.Net), slips.Count)));

        report.Sections.Add(section);
        AddProvisionalNote(report);
        return report;
    }

    public async Task<ReportDto?> ComponentSummaryAsync(int periodId)
    {
        var (report, slips) = await StartAsync(periodId, "Report.ComponentSummary");
        if (report == null) return null;

        var lines = slips.SelectMany(s => s.Lines.Select(l => (Slip: s, Line: l))).ToList();

        ReportSection Build(ComponentKind kind, string titleKey, decimal total)
        {
            var section = new ReportSection
            {
                Title = new Key(titleKey),
                Columns = Columns(("Component", false), ("Employees", true), ("Amount", true), ("ShareOfTotal", true))
            };
            foreach (var g in lines.Where(x => x.Line.Kind == kind).GroupBy(x => x.Line.ComponentCode).OrderBy(g => g.Min(x => x.Line.DisplayOrder)))
            {
                var amount = g.Sum(x => x.Line.Amount);
                var any = g.First().Line;
                section.Rows.Add(Row(NameHelper.Pick(any.NameAr, any.NameEn), g.Select(x => x.Slip.Id).Distinct().Count(), amount,
                    new Pct(total == 0 ? 0 : Math.Round(amount / total * 100m, 1))));
            }
            if (section.Rows.Count > 0)
                section.Rows.Add(Total(new Key("Total"), slips.Count, total, new Pct(100m)));
            return section;
        }

        report.Sections.Add(Build(ComponentKind.Earning, "Earnings", slips.Sum(s => s.Gross)));
        report.Sections.Add(Build(ComponentKind.Deduction, "Deductions", slips.Sum(s => s.TotalDeductions)));
        AddProvisionalNote(report);
        return report;
    }

    public async Task<ReportDto> MonthlyTrendAsync(int year)
    {
        var report = new ReportDto { Title = new Key("Report.MonthlyTrend"), Year = year };
        var periods = (await _uow.Periods.GetAllDescendingAsync()).Where(p => p.Year == year).OrderBy(p => p.Month).ToList();
        var slips = (await _uow.Repository<Payslip>().GetAllAsync()).GroupBy(s => s.PeriodId).ToDictionary(g => g.Key, g => g.ToList());

        var section = new ReportSection
        {
            Columns = Columns(("Period", false), ("Status", false), ("Employees", true), ("Gross", true), ("TotalDeductions", true), ("Net", true))
        };
        decimal gross = 0, ded = 0, net = 0;
        var provisional = false;
        foreach (var p in periods.Where(p => slips.ContainsKey(p.Id)))
        {
            var s = slips[p.Id];
            section.Rows.Add(Row(new Key($"Month.{p.Month}"), new Key($"PStatus.{p.Status}"), s.Count, s.Sum(x => x.Gross), s.Sum(x => x.TotalDeductions), s.Sum(x => x.Net)));
            gross += s.Sum(x => x.Gross); ded += s.Sum(x => x.TotalDeductions); net += s.Sum(x => x.Net);
            provisional |= p.Status is PeriodStatus.Open or PeriodStatus.Calculated;
        }
        if (section.Rows.Count > 0)
            section.Rows.Add(Total(new Key("Total"), null, null, gross, ded, net));

        report.Sections.Add(section);
        if (provisional) report.Notes.Add(new Key("ReportProvisional"));
        return report;
    }

    public async Task<ReportDto?> CompanyCostAsync(int periodId)
    {
        var (report, slips) = await StartAsync(periodId, "Report.CompanyCost");
        if (report == null) return null;

        // The company's insurance share in effect on the last day of the month, like pay values in the payroll run
        var refDate = PayrollRules.ReferenceDate(report.Year!.Value, report.Month!.Value);
        var shares = (await _uow.Repository<EmployeeCompanyShare>().GetAllAsync()).GroupBy(s => s.EmployeeId)
            .ToDictionary(g => g.Key, g => g.Where(s => s.EffectiveFrom.Date <= refDate).OrderByDescending(s => s.EffectiveFrom).FirstOrDefault());

        var rows = slips.Select(s =>
        {
            var share = shares.GetValueOrDefault(s.EmployeeId);
            return (Slip: s, Social: share?.SocialInsShare ?? 0m, Medical: share?.MedicalInsShare ?? 0m, HasShare: share != null);
        }).OrderBy(x => x.Slip.EmployeeCode).ToList();

        var byBranch = new ReportSection
        {
            Title = new Key("ByBranch"),
            Columns = Columns(("Branch", false), ("Employees", true), ("Gross", true), ("SocialInsShare", true), ("MedicalInsShare", true), ("TotalCost", true))
        };
        foreach (var g in rows.GroupBy(r => r.Slip.BranchNameAr).OrderBy(g => g.Key))
        {
            var first = g.First().Slip;
            byBranch.Rows.Add(Row(NameHelper.Pick(first.BranchNameAr, first.BranchNameEn), g.Count(), g.Sum(r => r.Slip.Gross),
                g.Sum(r => r.Social), g.Sum(r => r.Medical), g.Sum(r => r.Slip.Gross + r.Social + r.Medical)));
        }

        var byEmployee = new ReportSection
        {
            Title = new Key("ByEmployee"),
            Columns = Columns(("Code", false), ("Name", false), ("Branch", false), ("Gross", true), ("SocialInsShare", true), ("MedicalInsShare", true), ("TotalCost", true))
        };
        foreach (var r in rows)
            byEmployee.Rows.Add(Row(r.Slip.EmployeeCode, NameHelper.Pick(r.Slip.EmployeeNameAr, r.Slip.EmployeeNameEn),
                NameHelper.Pick(r.Slip.BranchNameAr, r.Slip.BranchNameEn), r.Slip.Gross, r.Social, r.Medical, r.Slip.Gross + r.Social + r.Medical));

        if (rows.Count > 0)
        {
            var gross = rows.Sum(r => r.Slip.Gross); var soc = rows.Sum(r => r.Social); var med = rows.Sum(r => r.Medical);
            byBranch.Rows.Add(Total(new Key("Total"), rows.Count, gross, soc, med, gross + soc + med));
            byEmployee.Rows.Add(Total(new Key("Total"), null, null, gross, soc, med, gross + soc + med));
        }

        report.Sections.Add(byBranch);
        report.Sections.Add(byEmployee);
        report.Notes.Add(new Key("CompanyCostNote"));
        var missing = rows.Count(r => !r.HasShare);
        if (missing > 0) report.Notes.Add(new Key("CompanyCostMissingShare", missing));
        AddProvisionalNote(report);
        return report;
    }

    // ---------- helpers ----------

    /// <summary>The month, its status and its payslips. Null report when the month does not exist.</summary>
    private async Task<(ReportDto? Report, List<Payslip> Slips)> StartAsync(int periodId, string titleKey)
    {
        var period = await _uow.Periods.GetByIdAsync(periodId);
        if (period == null) return (null, new List<Payslip>());

        var slips = await _uow.Payslips.GetByPeriodAsync(periodId);
        var report = new ReportDto
        {
            Title = new Key(titleKey), PeriodId = period.Id, Year = period.Year, Month = period.Month, Status = period.Status
        };
        return (report, slips);
    }

    /// <summary>Figures of a month that is not approved yet can still change.</summary>
    private static void AddProvisionalNote(ReportDto report)
    {
        if (report.Status is PeriodStatus.Open or PeriodStatus.Calculated) report.Notes.Add(new Key("ReportProvisional"));
    }

    private static List<ReportColumn> Columns(params (string Key, bool Numeric)[] cols) =>
        cols.Select(c => new ReportColumn { Header = new Key(c.Key), Numeric = c.Numeric }).ToList();

    private static ReportRow Row(params object?[] cells) => new() { Cells = cells.ToList() };
    private static ReportRow Total(params object?[] cells) => new() { Cells = cells.ToList(), IsTotal = true };
    private static decimal Avg(decimal total, int count) => count == 0 ? 0 : Math.Round(total / count, 2);
}
