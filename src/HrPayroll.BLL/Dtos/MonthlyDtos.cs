using HrPayroll.DAL.Enums;

namespace HrPayroll.BLL.Dtos;

public class PeriodDto
{
    public int Id { get; set; }
    public int Year { get; set; }
    public int Month { get; set; }
    public PeriodStatus Status { get; set; }
    /// <summary>Monthly values can be changed until the period is approved.</summary>
    public bool IsEditable => Status is PeriodStatus.Open or PeriodStatus.Calculated;
}

public class PeriodListItemDto : PeriodDto
{
    public int EntryCount { get; set; }
    public int EmployeeCount { get; set; }
}

public class GridColumnDto
{
    public int ComponentId { get; set; }
    public string Code { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public ComponentKind Kind { get; set; }
}

public class GridRowDto
{
    public int EmployeeId { get; set; }
    public string Code { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string BranchName { get; set; } = string.Empty;
    /// <summary>Positive amounts by component id; missing means no entry.</summary>
    public Dictionary<int, decimal> Amounts { get; set; } = new();
}

public class MonthlyGridDto
{
    public PeriodDto Period { get; set; } = new();
    public List<GridColumnDto> Columns { get; set; } = new();
    public List<GridRowDto> Rows { get; set; } = new();
    public Dictionary<int, decimal> Totals { get; set; } = new();
}

public class GridCellDto
{
    public int EmployeeId { get; set; }
    public int ComponentId { get; set; }
    /// <summary>Zero (or blank) removes the entry.</summary>
    public decimal Amount { get; set; }
}

public class MonthlyImportOptionsDto
{
    /// <summary>When false, a cell that already has a different value is kept and reported instead of overwritten.</summary>
    public bool OverwriteExisting { get; set; } = true;
    /// <summary>Validate and report without saving anything.</summary>
    public bool DryRun { get; set; } = true;
}

public class MonthlyImportReportDto
{
    public bool DryRun { get; set; }
    public bool FileUnreadable { get; set; }
    public int RowsRead { get; set; }
    public int RowsImported { get; set; }
    public int RowsSkipped { get; set; }
    public int RowsOtherMonth { get; set; }
    public int EntriesAdded { get; set; }
    public int EntriesUpdated { get; set; }
    public int EntriesUnchanged { get; set; }
    public int EntriesRemoved { get; set; }
    public List<ImportMessageDto> Messages { get; set; } = new();
    public int ErrorCount => Messages.Count(m => m.IsError);
}
