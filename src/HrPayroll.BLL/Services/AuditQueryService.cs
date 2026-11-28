using System.Text.Encodings.Web;
using System.Text.Json;
using HrPayroll.BLL.Dtos;
using HrPayroll.BLL.Services.Interfaces;
using HrPayroll.DAL.Common;
using HrPayroll.DAL.Repositories.Interfaces;

namespace HrPayroll.BLL.Services;

public class AuditQueryService : IAuditQueryService
{
    // Arabic stays readable; the page HTML-encodes everything it prints.
    private static readonly JsonSerializerOptions Pretty = new() { WriteIndented = true, Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    private readonly IUnitOfWork _uow;

    public AuditQueryService(IUnitOfWork uow) => _uow = uow;

    public async Task<PagedResult<AuditRowDto>> GetPagedAsync(AuditQueryDto q)
    {
        var filter = new AuditFilter
        {
            // Dates are picked in local time; timestamps are stored in UTC. "To" is inclusive of the whole day.
            FromUtc = q.FromLocalDate.HasValue ? DateTime.SpecifyKind(q.FromLocalDate.Value.Date, DateTimeKind.Local).ToUniversalTime() : null,
            ToUtc = q.ToLocalDate.HasValue ? DateTime.SpecifyKind(q.ToLocalDate.Value.Date.AddDays(1), DateTimeKind.Local).ToUniversalTime() : null,
            User = q.User, Action = q.Action, Entity = q.Entity, Text = q.Text, Page = q.Page, PageSize = q.PageSize
        };
        var page = await _uow.AuditLogs.GetPagedAsync(filter);

        return new PagedResult<AuditRowDto>
        {
            TotalCount = page.TotalCount, Page = page.Page, PageSize = page.PageSize,
            Items = page.Items.Select(a => new AuditRowDto
            {
                Id = a.Id, LocalTime = DateTime.SpecifyKind(a.Timestamp, DateTimeKind.Utc).ToLocalTime(), UserName = a.UserName,
                Action = a.Action, Entity = a.EntityName, EntityId = a.EntityId,
                OldValues = Format(a.OldValues), NewValues = Format(a.NewValues)
            }).ToList()
        };
    }

    public Task<List<string>> GetActionsAsync() => _uow.AuditLogs.GetActionsAsync();
    public Task<List<string>> GetEntitiesAsync() => _uow.AuditLogs.GetEntitiesAsync();

    private static string? Format(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return null;
        try { return JsonSerializer.Serialize(JsonDocument.Parse(json).RootElement, Pretty); }
        catch (JsonException) { return json; }   // not JSON: show as it is
    }
}
