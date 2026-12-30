using System.Text.Json;
using ServiceDesk.Application.Common.Interfaces;
using ServiceDesk.Domain.Audit;
using ServiceDesk.Infrastructure.Persistence;

namespace ServiceDesk.Infrastructure.Identity;

internal static class AuditWriter
{
    public static void Add(
        ServiceDeskDbContext dbContext,
        IClock clock,
        Guid? actorUserId,
        string entityType,
        string entityId,
        string action,
        object? metadata = null,
        string? fromState = null,
        string? toState = null,
        string? traceId = null,
        string actorKind = AuditLog.ActorKindUser)
    {
        dbContext.AuditLogs.Add(new AuditLog
        {
            ActorUserId = actorUserId,
            ActorKind = actorKind,
            EntityType = entityType,
            EntityId = entityId,
            Action = action,
            FromState = fromState,
            ToState = toState,
            SafeMetadataJson = metadata is null ? null : JsonSerializer.Serialize(metadata),
            TraceId = traceId,
            OccurredAtUtc = clock.UtcNow,
        });
    }
}
