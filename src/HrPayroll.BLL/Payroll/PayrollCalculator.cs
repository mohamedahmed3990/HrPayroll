using HrPayroll.DAL.Entities;
using HrPayroll.DAL.Enums;

namespace HrPayroll.BLL.Payroll;

/// <summary>A pay component as the calculator sees it (a snapshot of the configuration at calculation time).</summary>
public record ComponentDef(
    int Id, string Code, string NameAr, string NameEn, ComponentKind Kind, ComponentSource Source,
    CalcType CalcType, decimal Rate, int DisplayOrder);

/// <summary>Everything the calculator needs to know about one employee for one month.</summary>
public class EmployeeInput
{
    public int Id { get; init; }
    public decimal InsuredSalary { get; init; }
    /// <summary>Value of each fixed component in effect on the reference date (see <see cref="PayrollRules.ReferenceDate"/>).</summary>
    public IReadOnlyDictionary<int, decimal> FixedAmounts { get; init; } = new Dictionary<int, decimal>();
    /// <summary>Monthly variables entered for the period (positive amounts).</summary>
    public IReadOnlyDictionary<int, decimal> MonthlyAmounts { get; init; } = new Dictionary<int, decimal>();
}

public record LineCalc(ComponentDef Component, decimal Amount);

public class PayslipCalc
{
    public List<LineCalc> Lines { get; init; } = new();
    public decimal Gross { get; init; }
    /// <summary>A positive number: the sum of all deductions.</summary>
    public decimal TotalDeductions { get; init; }
    public decimal Net { get; init; }
    public List<string> Warnings { get; init; } = new();
}

public static class PayrollRules
{
    // Warning keys. They are stored on the payslip and localized by the UI as "Warn.<key>".
    public const string WarnNegativeNet = "NegativeNet";
    public const string WarnNoMonthlyInputs = "NoMonthlyInputs";
    public const string WarnTaxMismatch = "TaxMismatch";

    // The Excel notes that the tax is "usually the negative of company-borne tax"; these two system components drive that check.
    public const string IncomeTaxCode = "income_tax";
    public const string CompanyBorneTaxCode = "company_borne_tax";

    /// <summary>
    /// The date whose fixed pay values apply to a month: its last day. A change made during the month
    /// therefore applies to the whole month (there is no proration), and one that starts next month does not.
    /// </summary>
    public static DateTime ReferenceDate(int year, int month) => new(year, month, DateTime.DaysInMonth(year, month));

    /// <summary>
    /// The last day of the latest approved or locked month, or null when there is none. A fixed pay value starting on
    /// or before this date would apply to a month whose payslips are already final, so such a change is refused.
    /// </summary>
    public static DateTime? ClosedThrough(IEnumerable<PayrollPeriod> periods) =>
        periods.Where(p => p.Status is PeriodStatus.Approved or PeriodStatus.Locked)
               .Select(p => (DateTime?)ReferenceDate(p.Year, p.Month))
               .Max();

    /// <summary>Money rounding as Excel's ROUND does it: halves go away from zero (not banker's rounding).</summary>
    public static decimal Round(decimal value) => Math.Round(value, 2, MidpointRounding.AwayFromZero);
}

/// <summary>
/// The payroll rules, with no database and no clock. Same rules as the Excel payroll sheet:
/// gross = all earnings; total deductions = all deductions; net = gross - total deductions;
/// social insurance = round(insured salary x rate, 2).
/// Company contributions are calculated the same way but never change gross, deductions or net.
/// </summary>
public class PayrollCalculator
{
    public PayslipCalc Calculate(EmployeeInput employee, IReadOnlyList<ComponentDef> components)
    {
        var lines = new List<LineCalc>();

        foreach (var def in components.OrderBy(c => c.DisplayOrder).ThenBy(c => c.Id))
        {
            var amount = AmountOf(employee, def);
            if (amount != 0m) lines.Add(new LineCalc(def, amount));
        }

        var gross = lines.Where(l => l.Component.Kind == ComponentKind.Earning).Sum(l => l.Amount);
        var deductions = lines.Where(l => l.Component.Kind == ComponentKind.Deduction).Sum(l => l.Amount);
        var net = gross - deductions;

        return new PayslipCalc
        {
            Lines = lines, Gross = gross, TotalDeductions = deductions, Net = net,
            Warnings = WarningsFor(employee, components, lines, net)
        };
    }

    private static decimal AmountOf(EmployeeInput employee, ComponentDef def)
    {
        var raw = def.Source switch
        {
            ComponentSource.Fixed => employee.FixedAmounts.GetValueOrDefault(def.Id),
            ComponentSource.Monthly => employee.MonthlyAmounts.GetValueOrDefault(def.Id),
            ComponentSource.Calculated => def.CalcType == CalcType.PercentOfInsuredSalary
                ? employee.InsuredSalary * def.Rate
                : 0m,
            _ => 0m
        };
        return PayrollRules.Round(raw);
    }

    private static List<string> WarningsFor(EmployeeInput employee, IReadOnlyList<ComponentDef> components, List<LineCalc> lines, decimal net)
    {
        var warnings = new List<string>();
        if (net < 0) warnings.Add(PayrollRules.WarnNegativeNet);
        if (employee.MonthlyAmounts.Count == 0) warnings.Add(PayrollRules.WarnNoMonthlyInputs);

        var hasBoth = components.Any(c => c.Code == PayrollRules.IncomeTaxCode) && components.Any(c => c.Code == PayrollRules.CompanyBorneTaxCode);
        if (hasBoth)
        {
            decimal Of(string code) => lines.Where(l => l.Component.Code == code).Sum(l => l.Amount);
            if (Of(PayrollRules.IncomeTaxCode) != Of(PayrollRules.CompanyBorneTaxCode)) warnings.Add(PayrollRules.WarnTaxMismatch);
        }
        return warnings;
    }
}
