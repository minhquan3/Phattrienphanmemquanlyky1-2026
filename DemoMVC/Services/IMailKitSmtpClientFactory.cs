using MailKit.Net.Smtp;

namespace DemoMVC.Services;

public interface IMailKitSmtpClientFactory
{
    SmtpClient Create();
}

public sealed class MailKitSmtpClientFactory : IMailKitSmtpClientFactory
{
    public SmtpClient Create()
    {
        return new SmtpClient();
    }
}
