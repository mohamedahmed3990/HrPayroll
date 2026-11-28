namespace HrPayroll.DAL.Entities;

/// <summary>Monthly variable (commission, buffet, loan...). Always positive; Kind decides the sign.</summary>
public class MonthlyInput : BaseEntity
{
    public int PeriodId { get; set; }
    public PayrollPeriod Period { get; set; } = null!;
    public int EmployeeId { get; set; }
    public Employee Employee { get; set; } = null!;
    public int ComponentId { get; set; }
    public PayComponent Component { get; set; } = null!;
    public decimal Amount { get; set; }
}
