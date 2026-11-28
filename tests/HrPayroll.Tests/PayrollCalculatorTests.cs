using HrPayroll.BLL.Payroll;
using HrPayroll.DAL.Enums;
using Xunit;

namespace HrPayroll.Tests;

/// <summary>The payroll rules in isolation: no database, no Excel, no clock.</summary>
public class PayrollCalculatorTests
{
    private static readonly ComponentDef Basic = new(1, "basic_salary", "الراتب الاساسى", "Basic salary", ComponentKind.Earning, ComponentSource.Fixed, CalcType.None, 0, 1);
    private static readonly ComponentDef Stones = new(2, "stones_commission", "عمولة احجار", "Stones", ComponentKind.Earning, ComponentSource.Monthly, CalcType.None, 0, 2);
    private static readonly ComponentDef Borne = new(3, "company_borne_tax", "تحمل الشركة", "Company-borne tax", ComponentKind.Earning, ComponentSource.Fixed, CalcType.None, 0, 3);
    private static readonly ComponentDef Buffet = new(4, "buffet_ded", "بوفيه", "Buffet", ComponentKind.Deduction, ComponentSource.Monthly, CalcType.None, 0, 4);
    private static readonly ComponentDef Tax = new(5, "income_tax", "الضرائب", "Income tax", ComponentKind.Deduction, ComponentSource.Fixed, CalcType.None, 0, 5);
    private static readonly ComponentDef Insurance = new(6, "social_ins_emp", "التامينات", "Social insurance", ComponentKind.Deduction, ComponentSource.Calculated, CalcType.PercentOfInsuredSalary, 0.11m, 6);
    private static readonly ComponentDef Loan = new(7, "loan_ded", "خصم سلفة", "Loan", ComponentKind.Deduction, ComponentSource.Monthly, CalcType.None, 0, 7);

    private static readonly ComponentDef[] All = { Basic, Stones, Borne, Buffet, Tax, Insurance, Loan };

    private static EmployeeInput Emp(decimal insured, Dictionary<int, decimal>? fixedAmounts = null, Dictionary<int, decimal>? monthly = null) =>
        new() { Id = 1, InsuredSalary = insured, FixedAmounts = fixedAmounts ?? new(), MonthlyAmounts = monthly ?? new() };

    private static PayslipCalc Run(EmployeeInput e) => new PayrollCalculator().Calculate(e, All);

    [Fact]
    public void Gross_is_all_earnings_deductions_are_all_deductions_and_net_is_the_difference()
    {
        // Employee 13103 from the real sheet, November 2026 (worked by hand from the Excel formulas)
        var calc = Run(Emp(16700,
            fixedAmounts: new() { [1] = 2000, [3] = 2291.66m, [5] = 2291.66m },
            monthly: new() { [4] = 24, [7] = 2000 }));

        Assert.Equal(4291.66m, calc.Gross);                       // 2000 + 2291.66
        Assert.Equal(1837.00m, calc.Lines.Single(l => l.Component.Code == "social_ins_emp").Amount);   // 16700 x 11%
        Assert.Equal(6152.66m, calc.TotalDeductions);              // 24 + 2291.66 + 2000 + 1837
        Assert.Equal(-1861.00m, calc.Net);                         // 4291.66 - 6152.66
    }

    [Fact]
    public void Insured_salary_is_not_part_of_gross()
    {
        var calc = Run(Emp(50000, fixedAmounts: new() { [1] = 1000 }));
        Assert.Equal(1000m, calc.Gross);
    }

    [Theory]
    [InlineData(16705.5, 1837.61)]    // 1837.605 exactly: Excel ROUND goes away from zero (banker's rounding would give 1837.60)
    [InlineData(16700, 1837.00)]
    [InlineData(1000.45, 110.05)]     // 110.0495 -> 110.05
    [InlineData(1000.40, 110.04)]     // 110.044 -> 110.04
    [InlineData(2500.5, 275.06)]      // 275.055 -> 275.06
    public void Insurance_is_rounded_the_way_excel_rounds(double insured, double expected)
    {
        var calc = Run(Emp((decimal)insured));
        Assert.Equal((decimal)expected, calc.Lines.Single(l => l.Component.Code == "social_ins_emp").Amount);
    }

    [Fact]
    public void Zero_values_make_no_lines_and_lines_follow_the_configured_order()
    {
        var calc = Run(Emp(1000, fixedAmounts: new() { [3] = 5, [1] = 100 }, monthly: new() { [2] = 0, [7] = 9 }));

        Assert.Equal(new[] { "basic_salary", "company_borne_tax", "social_ins_emp", "loan_ded" },
                     calc.Lines.Select(l => l.Component.Code).ToArray());      // stones = 0 is left out; order by DisplayOrder
    }

    [Fact]
    public void No_insured_salary_means_no_insurance_line()
    {
        Assert.DoesNotContain(Run(Emp(0, fixedAmounts: new() { [1] = 100 })).Lines, l => l.Component.Code == "social_ins_emp");
    }

    [Fact]
    public void Values_for_components_that_are_not_active_are_ignored()
    {
        // The loan component is not passed in (deactivated), so its monthly value must not count.
        var calc = new PayrollCalculator().Calculate(Emp(0, monthly: new() { [7] = 5000, [4] = 10 }), All.Where(c => c.Id != 7).ToList());
        Assert.Equal(10m, calc.TotalDeductions);
    }

    [Fact]
    public void Amounts_are_rounded_to_two_decimals()
    {
        var calc = Run(Emp(0, fixedAmounts: new() { [1] = 100.005m }));
        Assert.Equal(100.01m, calc.Gross);
    }

    [Fact]
    public void A_new_calculated_component_works_with_no_code_change()
    {
        var pension = new ComponentDef(8, "pension", "معاش", "Pension", ComponentKind.Deduction, ComponentSource.Calculated, CalcType.PercentOfInsuredSalary, 0.025m, 8);
        var calc = new PayrollCalculator().Calculate(Emp(10000, fixedAmounts: new() { [1] = 5000 }), All.Append(pension).ToList());
        Assert.Equal(250m, calc.Lines.Single(l => l.Component.Code == "pension").Amount);
        Assert.Equal(1100m + 250m, calc.TotalDeductions);
    }

    [Fact]
    public void Company_contribution_is_calculated_from_insured_salary_but_does_not_change_the_pay()
    {
        var company = new ComponentDef(10, "social_ins_company", "حصة الشركة في التأمينات", "Company social insurance share",
            ComponentKind.CompanyContribution, ComponentSource.Calculated, CalcType.PercentOfInsuredSalary, 0.1875m, 10);
        var e = Emp(16700, fixedAmounts: new() { [1] = 5000 });

        var without = new PayrollCalculator().Calculate(e, All);
        var with = new PayrollCalculator().Calculate(e, All.Append(company).ToList());

        Assert.Equal(3131.25m, with.Lines.Single(l => l.Component.Code == "social_ins_company").Amount);   // 16700 x 18.75%
        Assert.Equal(without.Gross, with.Gross);
        Assert.Equal(without.TotalDeductions, with.TotalDeductions);
        Assert.Equal(without.Net, with.Net);
    }

    [Fact]
    public void Calculated_component_without_a_calculation_type_gives_nothing()
    {
        var odd = new ComponentDef(9, "odd", "x", "x", ComponentKind.Deduction, ComponentSource.Calculated, CalcType.None, 0.5m, 9);
        Assert.DoesNotContain(new PayrollCalculator().Calculate(Emp(1000), new[] { odd }).Lines, l => l.Component.Code == "odd");
    }

    // ---------- warnings ----------

    [Fact]
    public void Negative_net_is_warned_not_blocked()
    {
        var calc = Run(Emp(0, fixedAmounts: new() { [1] = 100 }, monthly: new() { [7] = 500 }));
        Assert.Equal(-400m, calc.Net);
        Assert.Contains(PayrollRules.WarnNegativeNet, calc.Warnings);
    }

    [Fact]
    public void Missing_monthly_inputs_are_warned()
    {
        Assert.Contains(PayrollRules.WarnNoMonthlyInputs, Run(Emp(0, fixedAmounts: new() { [1] = 100 })).Warnings);
        Assert.DoesNotContain(PayrollRules.WarnNoMonthlyInputs, Run(Emp(0, fixedAmounts: new() { [1] = 100 }, monthly: new() { [4] = 1 })).Warnings);
    }

    [Fact]
    public void Tax_that_differs_from_company_borne_tax_is_warned()
    {
        var mismatch = Run(Emp(0, fixedAmounts: new() { [3] = 2291.66m, [5] = 1000 }, monthly: new() { [4] = 1 }));
        Assert.Contains(PayrollRules.WarnTaxMismatch, mismatch.Warnings);

        var match = Run(Emp(0, fixedAmounts: new() { [3] = 2291.66m, [5] = 2291.66m }, monthly: new() { [4] = 1 }));
        Assert.DoesNotContain(PayrollRules.WarnTaxMismatch, match.Warnings);

        var neither = Run(Emp(0, fixedAmounts: new() { [1] = 100 }, monthly: new() { [4] = 1 }));
        Assert.DoesNotContain(PayrollRules.WarnTaxMismatch, neither.Warnings);
    }

    [Fact]
    public void Clean_payslip_has_no_warnings()
    {
        var calc = Run(Emp(16700, fixedAmounts: new() { [1] = 20000 }, monthly: new() { [4] = 24 }));
        Assert.Empty(calc.Warnings);
    }

    // ---------- reference date ----------

    [Theory]
    [InlineData(2026, 11, 30)]
    [InlineData(2026, 12, 31)]
    [InlineData(2026, 2, 28)]
    [InlineData(2028, 2, 29)]
    public void The_reference_date_is_the_last_day_of_the_month(int year, int month, int day) =>
        Assert.Equal(new DateTime(year, month, day), PayrollRules.ReferenceDate(year, month));
}
