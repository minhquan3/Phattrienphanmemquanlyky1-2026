using System.Collections.Concurrent;
using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using DemoMVC.Configuration;
using DemoMVC.Services;
using MailKit.Net.Smtp;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Xunit;

namespace DemoMVC.Tests.Services;

public sealed class SmtpAccountEmailSenderTests
{
    [Fact]
    public async Task StartTlsModeFailsWithoutSendingCredentialsToPlainSmtpServer()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        var commands = new ConcurrentQueue<string>();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));

        var serverTask = Task.Run(async () =>
        {
            using var connection =
                await listener.AcceptTcpClientAsync(timeout.Token);
            using var stream = connection.GetStream();
            using var reader = new StreamReader(stream, Encoding.ASCII);
            using var writer = new StreamWriter(
                stream,
                Encoding.ASCII,
                leaveOpen: true)
            {
                AutoFlush = true,
                NewLine = "\r\n"
            };

            await writer.WriteLineAsync("220 test sink ready");
            var greeting = await reader.ReadLineAsync(timeout.Token);
            if (greeting is not null)
            {
                commands.Enqueue(greeting);
            }

            await writer.WriteLineAsync("250-test sink");
            await writer.WriteLineAsync("250 SIZE 100000");
        }, timeout.Token);

        var logger = new CapturingLogger<SmtpAccountEmailSender>();
        var sender = new SmtpAccountEmailSender(
            Options.Create(CreateOptions(port)),
            logger,
            new MailKitSmtpClientFactory());

        var status = await sender.SendConfirmationAsync(
            "recipient@example.test",
            "https://example.test/confirm?code=secret-token",
            timeout.Token);
        await serverTask;

        Assert.Equal(AccountEmailDeliveryStatus.Failed, status);
        Assert.Contains(commands, command => command.StartsWith("EHLO "));
        Assert.DoesNotContain(commands, command =>
            command.Contains("AUTH", StringComparison.OrdinalIgnoreCase));

        var logOutput = string.Join(Environment.NewLine, logger.Messages);
        Assert.DoesNotContain("test-only-smtp-password", logOutput);
        Assert.DoesNotContain("secret-token", logOutput);
        Assert.DoesNotContain(
            "https://example.test/confirm",
            logOutput);
    }

    [Fact]
    public async Task SendsMessageOnlyAfterLocalStartTlsSmtpServerAcceptsIt()
    {
        using var rsa = RSA.Create(2048);
        var certificateRequest = new CertificateRequest(
            "CN=localhost",
            rsa,
            HashAlgorithmName.SHA256,
            RSASignaturePadding.Pkcs1);
        using var generatedCertificate = certificateRequest.CreateSelfSigned(
            DateTimeOffset.UtcNow.AddMinutes(-1),
            DateTimeOffset.UtcNow.AddHours(1));
        var pfxPassword = Convert.ToBase64String(
            RandomNumberGenerator.GetBytes(32));
        var certificatePfx = generatedCertificate.Export(
            X509ContentType.Pfx,
            pfxPassword);
        using var certificate = X509CertificateLoader.LoadPkcs12(
            certificatePfx,
            pfxPassword,
            X509KeyStorageFlags.Exportable | X509KeyStorageFlags.UserKeySet);
        CryptographicOperations.ZeroMemory(certificatePfx);
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));

        var sinkTask = RunStartTlsSmtpSinkAsync(
            listener,
            certificate,
            timeout.Token);
        var sender = new SmtpAccountEmailSender(
            Options.Create(CreateOptions(port)),
            new CapturingLogger<SmtpAccountEmailSender>(),
            new TestMailKitSmtpClientFactory());

        var status = await sender.SendConfirmationAsync(
            "recipient@example.test",
            "https://example.test/confirm?code=test-token",
            timeout.Token);
        var result = await sinkTask;

        Assert.Equal(AccountEmailDeliveryStatus.Sent, status);
        Assert.True(result.Authenticated);
        Assert.True(result.MessageAccepted);
    }

    [Fact]
    public void EmailOptionsRejectInsecureOrUnknownSecurityModes()
    {
        var options = CreateOptions(2525);
        options.Smtp.SecurityMode = "StartTlsWhenAvailable";
        var validationResults = new List<System.ComponentModel.DataAnnotations.ValidationResult>();

        var valid = System.ComponentModel.DataAnnotations.Validator.TryValidateObject(
            options,
            new System.ComponentModel.DataAnnotations.ValidationContext(options),
            validationResults,
            validateAllProperties: true);

        Assert.False(valid);
        Assert.Contains(
            validationResults,
            result => result.MemberNames.Contains("SecurityMode"));
    }

    private static EmailOptions CreateOptions(int port)
    {
        return new EmailOptions
        {
            FromAddress = "sender@example.test",
            FromName = "Test Sender",
            Smtp = new SmtpOptions
            {
                Host = "127.0.0.1",
                Port = port,
                Username = "test-user",
                Password = "test-only-smtp-password",
                SecurityMode = "StartTls"
            }
        };
    }

    private static async Task<(bool Authenticated, bool MessageAccepted)>
        RunStartTlsSmtpSinkAsync(
            TcpListener listener,
            X509Certificate2 certificate,
            CancellationToken cancellationToken)
    {
        using var connection =
            await listener.AcceptTcpClientAsync(cancellationToken);
        Stream stream = connection.GetStream();
        SslStream? secureStream = null;
        var authenticated = false;
        var messageAccepted = false;

        try
        {
            await WriteSmtpLineAsync(stream, "220 local test sink ready", cancellationToken);
            while (true)
            {
                var command = await ReadSmtpLineAsync(stream, cancellationToken);
                if (command is null)
                {
                    break;
                }

                if (command.StartsWith("EHLO ", StringComparison.OrdinalIgnoreCase))
                {
                    await WriteSmtpLineAsync(stream, "250-local test sink", cancellationToken);
                    if (secureStream is null)
                    {
                        await WriteSmtpLineAsync(stream, "250-STARTTLS", cancellationToken);
                        await WriteSmtpLineAsync(
                            stream,
                            "250 SIZE 100000",
                            cancellationToken);
                    }
                    else
                    {
                        await WriteSmtpLineAsync(
                            stream,
                            "250-AUTH PLAIN LOGIN",
                            cancellationToken);
                        await WriteSmtpLineAsync(
                            stream,
                            "250 SIZE 100000",
                            cancellationToken);
                    }
                }
                else if (command.Equals("STARTTLS", StringComparison.OrdinalIgnoreCase))
                {
                    await WriteSmtpLineAsync(stream, "220 begin TLS", cancellationToken);
                    secureStream = new SslStream(stream, leaveInnerStreamOpen: true);
                    await secureStream.AuthenticateAsServerAsync(
                        new SslServerAuthenticationOptions
                        {
                            ServerCertificate = certificate
                        },
                        cancellationToken);
                    stream = secureStream;
                }
                else if (command.StartsWith("AUTH PLAIN", StringComparison.OrdinalIgnoreCase))
                {
                    if (command.Split(' ', StringSplitOptions.RemoveEmptyEntries).Length < 3)
                    {
                        await WriteSmtpLineAsync(stream, "334 ", cancellationToken);
                        _ = await ReadSmtpLineAsync(stream, cancellationToken);
                    }

                    authenticated = true;
                    await WriteSmtpLineAsync(stream, "235 authentication accepted", cancellationToken);
                }
                else if (command.Equals("AUTH LOGIN", StringComparison.OrdinalIgnoreCase))
                {
                    await WriteSmtpLineAsync(stream, "334 VXNlcm5hbWU6", cancellationToken);
                    _ = await ReadSmtpLineAsync(stream, cancellationToken);
                    await WriteSmtpLineAsync(stream, "334 UGFzc3dvcmQ6", cancellationToken);
                    _ = await ReadSmtpLineAsync(stream, cancellationToken);
                    authenticated = true;
                    await WriteSmtpLineAsync(stream, "235 authentication accepted", cancellationToken);
                }
                else if (command.StartsWith("MAIL FROM:", StringComparison.OrdinalIgnoreCase)
                    || command.StartsWith("RCPT TO:", StringComparison.OrdinalIgnoreCase))
                {
                    await WriteSmtpLineAsync(stream, "250 accepted", cancellationToken);
                }
                else if (command.Equals("DATA", StringComparison.OrdinalIgnoreCase))
                {
                    await WriteSmtpLineAsync(stream, "354 send message data", cancellationToken);
                    while (await ReadSmtpLineAsync(stream, cancellationToken) is { } line
                        && line != ".")
                    {
                    }

                    messageAccepted = true;
                    await WriteSmtpLineAsync(stream, "250 message accepted", cancellationToken);
                }
                else if (command.Equals("QUIT", StringComparison.OrdinalIgnoreCase))
                {
                    await WriteSmtpLineAsync(stream, "221 bye", cancellationToken);
                    break;
                }
                else
                {
                    await WriteSmtpLineAsync(stream, "250 accepted", cancellationToken);
                }
            }
        }
        finally
        {
            secureStream?.Dispose();
        }

        return (authenticated, messageAccepted);
    }

    private static async Task<string?> ReadSmtpLineAsync(
        Stream stream,
        CancellationToken cancellationToken)
    {
        var bytes = new List<byte>();
        var oneByte = new byte[1];
        while (await stream.ReadAsync(oneByte, cancellationToken) is var read && read > 0)
        {
            if (oneByte[0] == (byte)'\n')
            {
                return Encoding.ASCII.GetString(bytes.ToArray()).TrimEnd('\r');
            }

            bytes.Add(oneByte[0]);
        }

        return bytes.Count == 0
            ? null
            : Encoding.ASCII.GetString(bytes.ToArray()).TrimEnd('\r');
    }

    private static async Task WriteSmtpLineAsync(
        Stream stream,
        string line,
        CancellationToken cancellationToken)
    {
        var bytes = Encoding.ASCII.GetBytes(line + "\r\n");
        await stream.WriteAsync(bytes, cancellationToken);
        await stream.FlushAsync(cancellationToken);
    }

    private sealed class TestMailKitSmtpClientFactory : IMailKitSmtpClientFactory
    {
        public SmtpClient Create()
        {
            var client = new SmtpClient();
            // Trust the generated certificate only for this loopback SMTP sink.
            client.ServerCertificateValidationCallback =
                (_, certificate, _, _) => certificate is not null;
            return client;
        }
    }

    private sealed class CapturingLogger<T> : ILogger<T>
    {
        public List<string> Messages { get; } = [];

        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull
        {
            return null;
        }

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(
            LogLevel logLevel,
            EventId eventId,
            TState state,
            Exception? exception,
            Func<TState, Exception?, string> formatter)
        {
            Messages.Add(formatter(state, exception));
        }
    }
}
