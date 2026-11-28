using HrPayroll.DAL.Enums;

namespace HrPayroll.DAL.Entities;

public class PayrollPeriod : BaseEntity
{
    public int Year { get; set; }
    public int Month { get; set; }
    public PeriodStatus Status { get; set; } = PeriodStatus.Open;
    public DateTime? CalculatedAt { get; set; }
    public string? ApprovedBy { get; set; }
    public DateTime? ApprovedAt { get; set; }
    public string? LockedBy { get; set; }
    public DateTime? LockedAt { get; set; }
}
