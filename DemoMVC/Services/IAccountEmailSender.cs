namespace DemoMVC.Services;

public enum AccountEmailDeliveryStatus
{
    NotConfigured,
    Sent,
    Failed
}

public interface IAccountEmailSender
{
    Task<AccountEmailDeliveryStatus> SendConfirmationAsync(
        string recipientEmail,
        string confirmationUrl,
        CancellationToken cancellationToken = default);

    Task<AccountEmailDeliveryStatus> SendPasswordResetAsync(
        string recipientEmail,
        string passwordResetUrl,
        CancellationToken cancellationToken = default);
}
