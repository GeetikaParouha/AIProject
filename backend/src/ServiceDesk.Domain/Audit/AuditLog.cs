namespace ServiceDesk.Domain.Audit;

public sealed class AuditLog
{
    public const string ActorKindUser = "User";
    public const string ActorKindSystem = "System";

    public long AuditId { get; set; }

    public Guid? ActorUserId { get; set; }

    public string ActorKind { get; set; } = ActorKindSystem;

    public string EntityType { get; set; } = string.Empty;

    public string EntityId { get; set; } = string.Empty;

    public string Action { get; set; } = string.Empty;

    public string? FromState { get; set; }

    public string? ToState { get; set; }

    public string? SafeMetadataJson { get; set; }

    public string? TraceId { get; set; }

    public DateTime OccurredAtUtc { get; set; }
}
