using System.Collections.Concurrent;
using ServiceDesk.Application.Common.Interfaces;

namespace ServiceDesk.IntegrationTests.Support;

public sealed class FakeAccountEmailSender : IAccountEmailSender
{
    private readonly ConcurrentQueue<AccountInvitation> _invitations = new();
    private readonly ConcurrentQueue<AccountPasswordReset> _passwordResets = new();

    public IReadOnlyCollection<AccountInvitation> Invitations => _invitations.ToArray();

    public IReadOnlyCollection<AccountPasswordReset> PasswordResets => _passwordResets.ToArray();

    public Task SendInvitationAsync(AccountInvitation invitation, CancellationToken cancellationToken)
    {
        _invitations.Enqueue(invitation);
        return Task.CompletedTask;
    }

    public Task SendPasswordResetAsync(AccountPasswordReset notification, CancellationToken cancellationToken)
    {
        _passwordResets.Enqueue(notification);
        return Task.CompletedTask;
    }

    public AccountInvitation LatestInvitationFor(string email) =>
        _invitations.LastOrDefault(invitation =>
            string.Equals(invitation.Email, email, StringComparison.OrdinalIgnoreCase))
        ?? throw new InvalidOperationException($"No invitation was queued for '{email}'.");

    public AccountPasswordReset? LatestPasswordResetFor(string email) =>
        _passwordResets.LastOrDefault(reset =>
            string.Equals(reset.Email, email, StringComparison.OrdinalIgnoreCase));
}
