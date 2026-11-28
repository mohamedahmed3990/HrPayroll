using HrPayroll.DAL.Enums;

namespace HrPayroll.DAL.Entities;

public class PayslipLine : BaseEntity
{
    public int PayslipId { get; set; }
    public Payslip Payslip { get; set; } = null!;
    public int? ComponentId { get; set; }
    public string ComponentCode { get; set; } = string.Empty;
    public string NameAr { get; set; } = string.Empty;
    public string NameEn { get; set; } = string.Empty;
    public ComponentKind Kind { get; set; }
    public decimal Amount { get; set; }
    public int DisplayOrder { get; set; }
}
