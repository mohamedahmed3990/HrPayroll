using HrPayroll.DAL.Enums;

namespace HrPayroll.BLL.Dtos;

/// <summary>A text that is a resource key (localized by the UI), as opposed to plain data text such as a branch name.</summary>
public record Key(string Resource, object? Arg = null);

/// <summary>A percentage cell (12.5 means 12.5 percent).</summary>
public record Pct(decimal Value);

public class ReportColumn
{
    /// <summary>A <see cref="Key"/> or plain text (for names that come from data, such as a component name).</summary>
    public object Header { get; set; } = string.Empty;
    public bool Numeric { get; set; }
}

public class ReportRow
{
    /// <summary>string = data text, Key = localized, decimal = money, int = count, Pct = percentage, null = empty.</summary>
    public List<object?> Cells { get; set; } = new();
    public bool IsTotal { get; set; }
}

public class ReportSection
{
    public Key? Title { get; set; }
    public List<ReportColumn> Columns { get; set; } = new();
    public List<ReportRow> Rows { get; set; } = new();
}

public class ReportDto
{
    public Key Title { get; set; } = new("Reports");
    /// <summary>The month the report is about, when it is about one.</summary>
    public int? PeriodId { get; set; }
    public int? Year { get; set; }
    public int? Month { get; set; }
    public PeriodStatus? Status { get; set; }
    public List<ReportSection> Sections { get; set; } = new();
    public List<Key> Notes { get; set; } = new();
    /// <summary>True when there is nothing to report (for example the month has not been calculated).</summary>
    public bool IsEmpty => Sections.All(s => s.Rows.Count == 0);
}

/// <summary>A month that can be reported on (it has payslips).</summary>
public class ReportPeriodOption
{
    public int PeriodId { get; set; }
    public int Year { get; set; }
    public int Month { get; set; }
    public PeriodStatus Status { get; set; }
}

// ---------- dashboard ----------

public class TrendPointDto
{
    public int Year { get; set; }
    public int Month { get; set; }
    public decimal Gross { get; set; }
    public decimal Net { get; set; }
}

public class PayrollKpiDto
{
    public int PeriodId { get; set; }
    public int Year { get; set; }
    public int Month { get; set; }
    public PeriodStatus Status { get; set; }
    public int Employees { get; set; }
    public decimal Gross { get; set; }
    public decimal Deductions { get; set; }
    public decimal Net { get; set; }
    public int WarningCount { get; set; }
    public int NegativeNetCount { get; set; }
}

public class PendingPeriodDto
{
    public int PeriodId { get; set; }
    public int Year { get; set; }
    public int Month { get; set; }
    public PeriodStatus Status { get; set; }
    public int InputEntries { get; set; }
}

public class DashboardDto
{
    public int? ActiveEmployees { get; set; }
    public int? Branches { get; set; }
    public PayrollKpiDto? Latest { get; set; }
    /// <summary>Oldest first, at most the last six months that have payslips.</summary>
    public List<TrendPointDto> Trend { get; set; } = new();
    /// <summary>Months that still need action (Open or Calculated), newest first.</summary>
    public List<PendingPeriodDto> Pending { get; set; } = new();
}

// ---------- audit ----------

public class AuditQueryDto
{
    public DateTime? FromLocalDate { get; set; }
    public DateTime? ToLocalDate { get; set; }
    public string? User { get; set; }
    public string? Action { get; set; }
    public string? Entity { get; set; }
    public string? Text { get; set; }
    public int Page { get; set; } = 1;
    public int PageSize { get; set; } = 50;
}

public class AuditRowDto
{
    public long Id { get; set; }
    public DateTime LocalTime { get; set; }
    public string? UserName { get; set; }
    public string Action { get; set; } = string.Empty;
    public string Entity { get; set; } = string.Empty;
    public string? EntityId { get; set; }
    public string? OldValues { get; set; }
    public string? NewValues { get; set; }
}
