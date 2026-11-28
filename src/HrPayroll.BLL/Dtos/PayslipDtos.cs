using HrPayroll.DAL.Enums;

namespace HrPayroll.BLL.Dtos;

public class PayslipSummaryDto
{
    public int PeriodId { get; set; }
    public int Year { get; set; }
    public int Month { get; set; }
    public decimal Gross { get; set; }
    public decimal TotalDeductions { get; set; }
    public decimal Net { get; set; }
}

public class PayslipLineDto
{
    public string Name { get; set; } = string.Empty;
    /// <summary>Always positive; the section (earnings or deductions) says which way it counts.</summary>
    public decimal Amount { get; set; }
}

/// <summary>One payslip as it is shown and printed. Built from the saved snapshot, never from current data.</summary>
public class PayslipDetailDto
{
    public int PayslipId { get; set; }
    public int PeriodId { get; set; }
    public int Year { get; set; }
    public int Month { get; set; }
    public PeriodStatus PeriodStatus { get; set; }

    public string EmployeeCode { get; set; } = string.Empty;
    public string EmployeeName { get; set; } = string.Empty;
    public string BranchName { get; set; } = string.Empty;
    public DateTime? HireDate { get; set; }
    public decimal InsuredSalary { get; set; }

    public List<PayslipLineDto> Earnings { get; set; } = new();
    public List<PayslipLineDto> Deductions { get; set; } = new();
    public decimal Gross { get; set; }
    public decimal TotalDeductions { get; set; }
    public decimal Net { get; set; }

    /// <summary>Internal review flags. Filled for HR views only, never for the employee's own view.</summary>
    public List<string> Warnings { get; set; } = new();
}

/// <summary>What an employee sees on their own page.</summary>
public class MyPayDto
{
    public string EmployeeCode { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string BranchName { get; set; } = string.Empty;
    public DateTime HireDate { get; set; }
    public decimal InsuredSalary { get; set; }
    public bool IsActive { get; set; }
    /// <summary>The pay structure in effect today (fixed components with a value).</summary>
    public List<ComponentValueDto> CurrentPay { get; set; } = new();
    /// <summary>Approved or locked months only, newest first.</summary>
    public List<PayslipSummaryDto> History { get; set; } = new();
    public PayslipSummaryDto? Latest => History.FirstOrDefault();
}
