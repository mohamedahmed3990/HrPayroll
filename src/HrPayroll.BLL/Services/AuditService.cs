using System.Text.Encodings.Web;
using System.Text.Json;
using HrPayroll.BLL.Services.Interfaces;
using HrPayroll.DAL.Abstractions;
using HrPayroll.DAL.Entities;
using HrPayroll.DAL.Repositories.Interfaces;

namespace HrPayroll.BLL.Services;

public class AuditService : IAuditService
{
    // Arabic stays readable in the stored JSON (and searchable); the audit page HTML-encodes everything it prints.
    private static readonly JsonSerializerOptions Json = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    private readonly IUnitOfWork _uow;
    private readonly ICurrentUser? _current;

    public AuditService(IUnitOfWork uow, ICurrentUser? current = null)
    {
        _uow = uow;
        _current = current;
    }

    public async Task LogAsync(string action, string entityName, string? entityId = null,
                               object? oldValues = null, object? newValues = null,
                               string? userId = null, string? userName = null)
    {
        await _uow.Repository<AuditLog>().AddAsync(new AuditLog
        {
            Timestamp = DateTime.UtcNow,
            UserId = userId ?? _current?.UserId,
            UserName = userName ?? _current?.UserName,
            Action = action,
            EntityName = entityName,
            EntityId = entityId,
            OldValues = oldValues == null ? null : JsonSerializer.Serialize(oldValues, Json),
            NewValues = newValues == null ? null : JsonSerializer.Serialize(newValues, Json)
        });
        await _uow.CommitAsync();
    }
}
