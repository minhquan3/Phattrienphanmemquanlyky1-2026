namespace DemoMVC.Services;

public sealed class NonSendingAccountEmailSender : IAccountEmailSender
{
    public Task<AccountEmailDeliveryStatus> SendConfirmationAsync(
        string recipientEmail,
        string confirmationUrl,
        CancellationToken cancellationToken = default)
    {
        return Task.FromResult(AccountEmailDeliveryStatus.NotConfigured);
    }

    public Task<AccountEmailDeliveryStatus> SendPasswordResetAsync(
        string recipientEmail,
        string passwordResetUrl,
        CancellationToken cancellationToken = default)
    {
        return Task.FromResult(AccountEmailDeliveryStatus.NotConfigured);
    }
}
