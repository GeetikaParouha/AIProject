namespace ServiceDesk.Application.Common.Interfaces;

public interface IAccountEmailSender
{
    Task SendInvitationAsync(AccountInvitation invitation, CancellationToken cancellationToken);

    Task SendPasswordResetAsync(AccountPasswordReset notification, CancellationToken cancellationToken);
}

public sealed record AccountInvitation(Guid UserId, string Email, string FullName, string Token);

public sealed record AccountPasswordReset(Guid UserId, string Email, string FullName, string Token);
