namespace ServiceDesk.Domain.Notifications;

public sealed class OutboxMessage
{
    public const string StatusPending = "Pending";
    public const string StatusProcessing = "Processing";
    public const string StatusComplete = "Complete";
    public const string StatusFailed = "Failed";

    public Guid EventId { get; set; }

    public string EventKey { get; set; } = string.Empty;

    public string EventType { get; set; } = string.Empty;

    public string EntityId { get; set; } = string.Empty;

    public string MinimalPayloadJson { get; set; } = "{}";

    public int Attempts { get; set; }

    public string Status { get; set; } = StatusPending;

    public DateTime? LeaseUntilUtc { get; set; }

    public DateTime NextAttemptUtc { get; set; }

    public DateTime CreatedAtUtc { get; set; }
}
