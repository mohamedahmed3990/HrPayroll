namespace HrPayroll.DAL.Entities;

/// <summary>Immutable snapshot written when a period is calculated.</summary>
public class Payslip : BaseEntity
{
    public int PeriodId { get; set; }
    public PayrollPeriod Period { get; set; } = null!;
    public int EmployeeId { get; set; }
    public Employee Employee { get; set; } = null!;

    // Snapshot of employee data at calculation time
    public string EmployeeCode { get; set; } = string.Empty;
    public string EmployeeNameAr { get; set; } = string.Empty;
    public string? EmployeeNameEn { get; set; }
    public string BranchNameAr { get; set; } = string.Empty;
    public string? BranchNameEn { get; set; }
    public decimal InsuredSalary { get; set; }

    public decimal Gross { get; set; }
    /// <summary>Positive number: the sum of all deductions.</summary>
    public decimal TotalDeductions { get; set; }
    public decimal Net { get; set; }
    public string? Warnings { get; set; }

    public ICollection<PayslipLine> Lines { get; set; } = new List<PayslipLine>();
}
