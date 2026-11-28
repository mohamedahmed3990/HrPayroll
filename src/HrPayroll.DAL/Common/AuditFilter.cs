namespace HrPayroll.DAL.Common;

public class AuditFilter
{
    /// <summary>Inclusive start, in UTC (timestamps are stored in UTC).</summary>
    public DateTime? FromUtc { get; set; }
    /// <summary>Exclusive end, in UTC.</summary>
    public DateTime? ToUtc { get; set; }
    public string? User { get; set; }
    public string? Action { get; set; }
    public string? Entity { get; set; }
    /// <summary>Matches the entity id or anything inside the old/new values.</summary>
    public string? Text { get; set; }
    public int Page { get; set; } = 1;
    public int PageSize { get; set; } = 50;
}
