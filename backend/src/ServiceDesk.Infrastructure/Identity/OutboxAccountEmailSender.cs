using System.Text.Json;
using ServiceDesk.Application.Common.Interfaces;
using ServiceDesk.Domain.Notifications;
using ServiceDesk.Infrastructure.Persistence;

namespace ServiceDesk.Infrastructure.Identity;

/// <summary>
/// Queues account emails in the transactional outbox. The outbox worker and SMTP delivery arrive in
/// Sprint 7; only the non-sensitive user identifier is stored, and reset tokens are generated at
/// delivery time rather than persisted.
/// </summary>
public sealed class OutboxAccountEmailSender(ServiceDeskDbContext dbContext, IClock clock) : IAccountEmailSender
{
    public Task SendInvitationAsync(AccountInvitation invitation, CancellationToken cancellationToken)
    {
        AddOutboxMessage(
            eventKey: $"user-invited:{invitation.UserId:N}",
            eventType: "UserInvited",
            userId: invitation.UserId);
        return Task.CompletedTask;
    }

    public Task SendPasswordResetAsync(AccountPasswordReset notification, CancellationToken cancellationToken)
    {
        AddOutboxMessage(
            eventKey: $"password-reset:{notification.UserId:N}:{Guid.NewGuid():N}",
            eventType: "PasswordResetRequested",
            userId: notification.UserId);
        return Task.CompletedTask;
    }

    private void AddOutboxMessage(string eventKey, string eventType, Guid userId)
    {
        var now = clock.UtcNow;
        dbContext.OutboxMessages.Add(new OutboxMessage
        {
            EventId = Guid.NewGuid(),
            EventKey = eventKey,
            EventType = eventType,
            EntityId = userId.ToString(),
            MinimalPayloadJson = JsonSerializer.Serialize(new { userId = userId.ToString() }),
            Attempts = 0,
            Status = OutboxMessage.StatusPending,
            NextAttemptUtc = now,
            CreatedAtUtc = now,
        });
    }
}
