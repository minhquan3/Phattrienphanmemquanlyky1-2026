using System.IO;
using System.Net.Sockets;
using System.Text.Encodings.Web;
using DemoMVC.Configuration;
using MailKit;
using MailKit.Net.Smtp;
using MailKit.Security;
using Microsoft.Extensions.Options;
using MimeKit;

namespace DemoMVC.Services;

public sealed class SmtpAccountEmailSender : IAccountEmailSender
{
    private readonly EmailOptions _options;
    private readonly ILogger<SmtpAccountEmailSender> _logger;
    private readonly IMailKitSmtpClientFactory _clientFactory;

    public SmtpAccountEmailSender(
        IOptions<EmailOptions> options,
        ILogger<SmtpAccountEmailSender> logger,
        IMailKitSmtpClientFactory clientFactory)
    {
        _options = options.Value;
        _logger = logger;
        _clientFactory = clientFactory;
    }

    public Task<AccountEmailDeliveryStatus> SendConfirmationAsync(
        string recipientEmail,
        string confirmationUrl,
        CancellationToken cancellationToken = default)
    {
        var encodedUrl = HtmlEncoder.Default.Encode(confirmationUrl);
        return SendMessageAsync(
            recipientEmail,
            "Xác nhận địa chỉ email",
            $"Vui lòng mở liên kết sau để xác nhận email: {confirmationUrl}",
            $"<p>Vui lòng xác nhận địa chỉ email của bạn.</p>" +
            $"<p><a href=\"{encodedUrl}\">Xác nhận email</a></p>",
            cancellationToken);
    }

    public Task<AccountEmailDeliveryStatus> SendPasswordResetAsync(
        string recipientEmail,
        string passwordResetUrl,
        CancellationToken cancellationToken = default)
    {
        var encodedUrl = HtmlEncoder.Default.Encode(passwordResetUrl);
        return SendMessageAsync(
            recipientEmail,
            "Đặt lại mật khẩu",
            $"Vui lòng mở liên kết sau để đặt lại mật khẩu: {passwordResetUrl}",
            $"<p>Bạn đã yêu cầu đặt lại mật khẩu.</p>" +
            $"<p><a href=\"{encodedUrl}\">Đặt lại mật khẩu</a></p>",
            cancellationToken);
    }

    private async Task<AccountEmailDeliveryStatus> SendMessageAsync(
        string recipientEmail,
        string subject,
        string textBody,
        string htmlBody,
        CancellationToken cancellationToken)
    {
        var message = new MimeMessage();
        message.From.Add(new MailboxAddress(
            _options.FromName,
            _options.FromAddress));
        message.To.Add(MailboxAddress.Parse(recipientEmail));
        message.Subject = subject;
        message.Body = new BodyBuilder
        {
            TextBody = textBody,
            HtmlBody = htmlBody
        }.ToMessageBody();

        try
        {
            using var client = _clientFactory.Create();
            await client.ConnectAsync(
                _options.Smtp.Host,
                _options.Smtp.Port,
                GetSecureSocketOptions(_options.Smtp.SecurityMode),
                cancellationToken);
            await client.AuthenticateAsync(
                _options.Smtp.Username,
                _options.Smtp.Password,
                cancellationToken);
            await client.SendAsync(message, cancellationToken);
            await client.DisconnectAsync(true, cancellationToken);

            return AccountEmailDeliveryStatus.Sent;
        }
        catch (OperationCanceledException)
            when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception exception) when (IsSmtpFailure(exception))
        {
            _logger.LogError(
                "SMTP account email delivery failed ({FailureType}).",
                exception.GetType().Name);
            return AccountEmailDeliveryStatus.Failed;
        }
    }

    internal static SecureSocketOptions GetSecureSocketOptions(
        string securityMode)
    {
        return securityMode switch
        {
            "StartTls" => SecureSocketOptions.StartTls,
            "SslOnConnect" => SecureSocketOptions.SslOnConnect,
            _ => throw new InvalidOperationException(
                "The configured SMTP security mode is not supported.")
        };
    }

    private static bool IsSmtpFailure(Exception exception)
    {
        return exception is MailKit.Net.Smtp.SmtpCommandException
            or MailKit.Net.Smtp.SmtpProtocolException
            or MailKit.ServiceNotConnectedException
            or MailKit.ServiceNotAuthenticatedException
            or IOException
            or SocketException
            or TimeoutException
            or MailKit.Security.SslHandshakeException
            or System.Security.Authentication.AuthenticationException
            or MailKit.Security.AuthenticationException
            or NotSupportedException;
    }
}
