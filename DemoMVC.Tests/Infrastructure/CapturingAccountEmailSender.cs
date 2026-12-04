using System.Collections.Concurrent;
using DemoMVC.Services;

namespace DemoMVC.Tests.Infrastructure;

public sealed record CapturedConfirmationEmail(
    string RecipientEmail,
    string ConfirmationUrl);

public sealed record CapturedPasswordResetEmail(
    string RecipientEmail,
    string PasswordResetUrl);

public sealed class CapturingAccountEmailSender : IAccountEmailSender
{
    private readonly ConcurrentQueue<CapturedConfirmationEmail> _deliveries = [];
    private readonly ConcurrentQueue<CapturedPasswordResetEmail>
        _passwordResetDeliveries = [];

    public AccountEmailDeliveryStatus NextStatus { get; set; }
        = AccountEmailDeliveryStatus.Sent;

    public IReadOnlyCollection<CapturedConfirmationEmail> Deliveries =>
        _deliveries.ToArray();

    public IReadOnlyCollection<CapturedPasswordResetEmail>
        PasswordResetDeliveries => _passwordResetDeliveries.ToArray();

    public Task<AccountEmailDeliveryStatus> SendConfirmationAsync(
        string recipientEmail,
        string confirmationUrl,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        _deliveries.Enqueue(new CapturedConfirmationEmail(
            recipientEmail,
            confirmationUrl));
        return Task.FromResult(NextStatus);
    }

    public Task<AccountEmailDeliveryStatus> SendPasswordResetAsync(
        string recipientEmail,
        string passwordResetUrl,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        _passwordResetDeliveries.Enqueue(new CapturedPasswordResetEmail(
            recipientEmail,
            passwordResetUrl));
        return Task.FromResult(NextStatus);
    }

    public void Clear()
    {
        while (_deliveries.TryDequeue(out _))
        {
        }

        while (_passwordResetDeliveries.TryDequeue(out _))
        {
        }

        NextStatus = AccountEmailDeliveryStatus.Sent;
    }
}
