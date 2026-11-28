namespace HrPayroll.DAL.Entities;

/// <summary>Fixed value of a component for one employee, with effective dates (history).</summary>
public class EmployeeComponent : BaseEntity
{
    public int EmployeeId { get; set; }
    public Employee Employee { get; set; } = null!;
    public int ComponentId { get; set; }
    public PayComponent Component { get; set; } = null!;
    /// <summary>Always positive. PayComponent.Kind decides the sign.</summary>
    public decimal Amount { get; set; }
    public DateTime EffectiveFrom { get; set; }
    public DateTime? EffectiveTo { get; set; }
}
