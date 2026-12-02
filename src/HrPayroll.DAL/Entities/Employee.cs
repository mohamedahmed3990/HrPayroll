namespace HrPayroll.DAL.Entities;

public class Employee : BaseEntity
{
    /// <summary>emp_code: unique, never changes after creation.</summary>
    public string Code { get; set; } = string.Empty;
    public string NameAr { get; set; } = string.Empty;
    public string? NameEn { get; set; }
    public int BranchId { get; set; }
    public Branch Branch { get; set; } = null!;
    public DateTime HireDate { get; set; }
    /// <summary>Basis of social insurance. Not part of gross.</summary>
    public decimal InsuredSalary { get; set; }
    /// <summary>Bank account number (or IBAN) the salary is paid to. Optional.</summary>
    public string? AccountNumber { get; set; }
    public bool IsActive { get; set; } = true;
    /// <summary>Linked Identity user (AspNetUsers.Id), when the employee has a login.</summary>
    public string? UserId { get; set; }
    public ICollection<EmployeeComponent> Components { get; set; } = new List<EmployeeComponent>();
}
