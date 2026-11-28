using HrPayroll.DAL.Enums;

namespace HrPayroll.BLL.Dtos;

public class PayrollPeriodListItemDto
{
    public int Id { get; set; }
    public int Year { get; set; }
    public int Month { get; set; }
    public PeriodStatus Status { get; set; }
    public int PayslipCount { get; set; }
    public decimal TotalGross { get; set; }
    public decimal TotalDeductions { get; set; }
    public decimal TotalNet { get; set; }
    public int WarningCount { get; set; }
}

public class PayrollPeriodInfoDto
{
    public int Id { get; set; }
    public int Year { get; set; }
    public int Month { get; set; }
    public PeriodStatus Status { get; set; }
    public DateTime? CalculatedAt { get; set; }
    public string? ApprovedBy { get; set; }
    public DateTime? ApprovedAt { get; set; }
    public string? LockedBy { get; set; }
    public DateTime? LockedAt { get; set; }
}

public class SheetColumnDto
{
    public string Code { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string NameAr { get; set; } = string.Empty;
    public ComponentKind Kind { get; set; }
    public int DisplayOrder { get; set; }
}

public class SheetRowDto
{
    public int PayslipId { get; set; }
    public int EmployeeId { get; set; }
    public string Code { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string NameAr { get; set; } = string.Empty;
    public string BranchName { get; set; } = string.Empty;
    public string BranchNameAr { get; set; } = string.Empty;
    public decimal InsuredSalary { get; set; }
    /// <summary>Positive amounts by component code.</summary>
    public Dictionary<string, decimal> Amounts { get; set; } = new();
    public decimal Gross { get; set; }
    public decimal TotalDeductions { get; set; }
    public decimal Net { get; set; }
    public List<string> Warnings { get; set; } = new();
}

public class PayrollSheetDto
{
    public PayrollPeriodInfoDto Period { get; set; } = new();
    public List<SheetColumnDto> Columns { get; set; } = new();
    public List<SheetRowDto> Rows { get; set; } = new();
    public Dictionary<string, decimal> ColumnTotals { get; set; } = new();
    public decimal TotalGross { get; set; }
    public decimal TotalDeductions { get; set; }
    public decimal TotalNet { get; set; }
    public int WarningCount { get; set; }
    /// <summary>The saved payslips no longer match the current data: calculate again.</summary>
    public bool IsStale { get; set; }
}

public class CalculationResultDto
{
    public int EmployeesCalculated { get; set; }
    /// <summary>Active employees left out because they were hired after the end of the month.</summary>
    public int NotYetHired { get; set; }
    public int WarningCount { get; set; }
    public int NegativeNetCount { get; set; }
}
