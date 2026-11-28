namespace HrPayroll.DAL.Enums;

/// <summary>
/// CompanyContribution is paid by the company on top of the salary (e.g. the company's social insurance share):
/// it is calculated and stored on the payslip but is part of neither gross, deductions nor net, and employees do not see it.
/// </summary>
public enum ComponentKind { Earning = 1, Deduction = 2, CompanyContribution = 3 }

/// <summary>Where the value of a component comes from.</summary>
public enum ComponentSource
{
    Fixed = 1,       // per-employee value (EmployeeComponent)
    Monthly = 2,     // entered each month (MonthlyInput)
    Calculated = 3   // derived by the payroll engine (see CalcType)
}

public enum CalcType { None = 0, PercentOfInsuredSalary = 1 }

public enum PeriodStatus { Open = 1, Calculated = 2, Approved = 3, Locked = 4 }
