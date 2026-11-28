namespace HrPayroll.DAL.Entities;

/// <summary>Company insurance share per employee. Admin-only (was the hidden admin sheet).</summary>
public class EmployeeCompanyShare : BaseEntity
{
    public int EmployeeId { get; set; }
    public Employee Employee { get; set; } = null!;
    public DateTime EffectiveFrom { get; set; }
    public decimal SocialInsShare { get; set; }
    public decimal MedicalInsShare { get; set; }
}
