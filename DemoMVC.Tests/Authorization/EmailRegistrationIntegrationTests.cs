using System.Text;
using DemoMVC.Configuration;
using DemoMVC.Data;
using DemoMVC.Models;
using DemoMVC.Services;
using DemoMVC.Tests.Infrastructure;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace DemoMVC.Tests.Authorization;

public sealed class EmailRegistrationIntegrationTests
    : IClassFixture<IdentityTestWebApplicationFactory>
{
    private const string CanonicalOrigin = "https://localhost:7038";

    private readonly IdentityTestWebApplicationFactory _factory;

    public EmailRegistrationIntegrationTests(
        IdentityTestWebApplicationFactory factory)
    {
        _factory = factory;
    }

    [Fact]
    public async Task ForgotPasswordPageRendersEmailFormWithAntiforgery()
    {
        using var client = await TestMvcClient.CreateAsync(_factory, role: null);

        using var response = await client.SendAsync(
            HttpMethod.Get,
            "/Account/ForgotPassword");
        Assert.Equal(System.Net.HttpStatusCode.OK, response.StatusCode);

        var content = await response.Content.ReadAsStringAsync(
            TestContext.Current.CancellationToken);
        Assert.Contains("Quên mật khẩu", content);
        Assert.Contains("name=\"__RequestVerificationToken\"", content);
        Assert.Contains("name=\"Email\"", content);

        using var loginResponse = await client.SendAsync(
            HttpMethod.Get,
            "/Account/Login");
        Assert.Equal(System.Net.HttpStatusCode.OK, loginResponse.StatusCode);
        var loginContent = await loginResponse.Content.ReadAsStringAsync(
            TestContext.Current.CancellationToken);
        Assert.Contains("href=\"/Account/ForgotPassword\"", loginContent);

        using var invalidEmailResponse = await client.SendAsync(
            HttpMethod.Post,
            "/Account/ForgotPassword",
            formValues: new Dictionary<string, string>
            {
                ["Email"] = "not-an-email"
            });
        Assert.Equal(System.Net.HttpStatusCode.OK, invalidEmailResponse.StatusCode);
        Assert.Contains(
            "field-validation-error",
            await invalidEmailResponse.Content.ReadAsStringAsync(
                TestContext.Current.CancellationToken));
    }

    [Fact]
    public void InvalidCanonicalOriginFailsApplicationStartup()
    {
        using var factory = new IdentityTestWebApplicationFactory
        {
            CanonicalOriginOverride = "http://untrusted.example.test"
        };

        var exception = Record.Exception(() => factory.CreateClient());

        Assert.NotNull(exception);
        Assert.Contains(
            "EmailLinks:CanonicalOrigin",
            exception.ToString());
    }

    [Theory]
    [InlineData("https://localhost:7038", false, true)]
    [InlineData("https://localhost:7038", true, false)]
    [InlineData("http://example.test", false, false)]
    [InlineData("https://example.test/path", false, false)]
    public void CanonicalOriginRequiresHttpsRootAndPublicProductionHost(
        string value,
        bool isProduction,
        bool expected)
    {
        var options = new CanonicalOriginOptions { CanonicalOrigin = value };

        Assert.Equal(expected, options.TryGetOrigin(isProduction, out _));
    }

    [Fact]
    public async Task ForgotPasswordSendsResetEmailForConfirmedAccountButKeepsResponseGeneric()
    {
        var email = NewEmail();
        using var registration = await RegisterAsync(email);
        var client = registration.Client;
        var confirmation = GetDelivery(email, occurrence: 0);
        using var confirmationResponse = await client.SendAsync(
            HttpMethod.Get,
            new Uri(confirmation.ConfirmationUrl).PathAndQuery);
        Assert.Equal(System.Net.HttpStatusCode.OK, confirmationResponse.StatusCode);

        _factory.EmailSender.Clear();
        _factory.EmailSender.NextStatus = AccountEmailDeliveryStatus.Failed;
        using var knownEmailResponse = await client.SendAsync(
            HttpMethod.Post,
            "/Account/ForgotPassword",
            formValues: new Dictionary<string, string> { ["Email"] = email });
        using var unknownEmailResponse = await client.SendAsync(
            HttpMethod.Post,
            "/Account/ForgotPassword",
            formValues: new Dictionary<string, string>
            {
                ["Email"] = "missing-" + email
            });

        Assert.Equal(
            System.Net.HttpStatusCode.Redirect,
            knownEmailResponse.StatusCode);
        Assert.Equal(
            System.Net.HttpStatusCode.Redirect,
            unknownEmailResponse.StatusCode);
        Assert.Equal(
            knownEmailResponse.Headers.Location,
            unknownEmailResponse.Headers.Location);
        var resetDelivery = Assert.Single(_factory.EmailSender.PasswordResetDeliveries);
        Assert.Equal(email, resetDelivery.RecipientEmail);
        Assert.Contains("/Account/ResetPassword?", resetDelivery.PasswordResetUrl);
        Assert.Contains("code=", resetDelivery.PasswordResetUrl);
        AssertCanonicalHttpsUrl(resetDelivery.PasswordResetUrl);
        var confirmationPath =
            knownEmailResponse.Headers.Location?.OriginalString
            ?? throw new InvalidOperationException(
                "The forgot-password response did not include a redirect location.");
        var unknownConfirmationPath =
            unknownEmailResponse.Headers.Location?.OriginalString
            ?? throw new InvalidOperationException(
                "The unknown-email response did not include a redirect location.");

        using var knownConfirmationPage = await client.SendAsync(
            HttpMethod.Get,
            confirmationPath);
        using var unknownConfirmationPage = await client.SendAsync(
            HttpMethod.Get,
            unknownConfirmationPath);
        var confirmationBody = await knownConfirmationPage.Content.ReadAsStringAsync(
            TestContext.Current.CancellationToken);
        var unknownConfirmationBody =
            await unknownConfirmationPage.Content.ReadAsStringAsync(
                TestContext.Current.CancellationToken);
        Assert.Equal(confirmationBody, unknownConfirmationBody);
        Assert.Contains("Nếu địa chỉ email thuộc tài khoản đã xác nhận", confirmationBody);
        Assert.DoesNotContain(email, confirmationBody);
        Assert.DoesNotContain(resetDelivery.PasswordResetUrl, confirmationBody);
        Assert.DoesNotContain("code=", confirmationBody);
        Assert.DoesNotContain("test-only-placeholder", confirmationBody);
    }

    [Fact]
    public async Task ValidPasswordResetLinkRendersResetFormWithoutVisibleToken()
    {
        var email = NewEmail();
        using var registration = await RegisterAsync(email);
        var client = registration.Client;
        using var confirmationResponse = await client.SendAsync(
            HttpMethod.Get,
            new Uri(GetDelivery(email, occurrence: 0).ConfirmationUrl).PathAndQuery);
        Assert.Equal(System.Net.HttpStatusCode.OK, confirmationResponse.StatusCode);

        _factory.EmailSender.Clear();
        using var forgotPasswordResponse = await client.SendAsync(
            HttpMethod.Post,
            "/Account/ForgotPassword",
            formValues: new Dictionary<string, string> { ["Email"] = email });
        var resetDelivery = Assert.Single(_factory.EmailSender.PasswordResetDeliveries);
        var resetLink = new Uri(resetDelivery.PasswordResetUrl);
        var resetQuery = QueryHelpers.ParseQuery(resetLink.Query);
        var code = resetQuery["code"].ToString();

        using var resetPage = await client.SendAsync(
            HttpMethod.Get,
            resetLink.PathAndQuery);
        Assert.Equal(System.Net.HttpStatusCode.OK, resetPage.StatusCode);
        var html = await resetPage.Content.ReadAsStringAsync(
            TestContext.Current.CancellationToken);
        Assert.Contains("Đặt lại mật khẩu", html);
        Assert.Contains("name=\"Email\"", html);
        Assert.Contains("name=\"Code\"", html);
        Assert.Contains("name=\"__RequestVerificationToken\"", html);
        Assert.DoesNotContain(resetDelivery.PasswordResetUrl, html);
        var visibleHtml = System.Text.RegularExpressions.Regex.Replace(
            html,
            "<input[^>]*>",
            string.Empty,
            System.Text.RegularExpressions.RegexOptions.IgnoreCase);
        Assert.DoesNotContain(
            code,
            System.Net.WebUtility.HtmlDecode(visibleHtml));
        Assert.DoesNotContain("test-only-placeholder", html);
        Assert.Equal(
            System.Net.HttpStatusCode.Redirect,
            forgotPasswordResponse.StatusCode);
    }

    [Fact]
    public async Task ResetPasswordChangesCredentialsInvalidatesTokenAndKeepsRole()
    {
        using var reset = await CreatePasswordResetRequestAsync();
        using var response = await reset.Account.Client.SendAsync(
            HttpMethod.Post,
            "/Account/ResetPassword",
            formValues: new Dictionary<string, string>
            {
                ["Email"] = reset.Email,
                ["Code"] = reset.Code,
                ["Password"] = NewTestPassword,
                ["ConfirmPassword"] = NewTestPassword,
                ["Role"] = "Admin"
            });

        Assert.Equal(System.Net.HttpStatusCode.OK, response.StatusCode);
        var content = await response.Content.ReadAsStringAsync(
            TestContext.Current.CancellationToken);
        Assert.Contains("Mật khẩu đã được đặt lại thành công", content);
        Assert.DoesNotContain(reset.Email, content);
        Assert.DoesNotContain(reset.Code, content);
        Assert.DoesNotContain(reset.PasswordResetUrl, content);
        Assert.DoesNotContain("test-only-placeholder", content);
        await AssertUserEmailConfirmedAsync(reset.Email, expected: true);
        await AssertUserHasRoleAsync(reset.Email, "User");

        using var oldTokenResponse = await reset.Account.Client.SendAsync(
            HttpMethod.Post,
            "/Account/ResetPassword",
            formValues: new Dictionary<string, string>
            {
                ["Email"] = reset.Email,
                ["Code"] = reset.Code,
                ["Password"] = "YetAnotherPassword123!",
                ["ConfirmPassword"] = "YetAnotherPassword123!"
            });
        Assert.Equal(System.Net.HttpStatusCode.OK, oldTokenResponse.StatusCode);
        Assert.Contains(
            "không hợp lệ, đã hết hạn hoặc đã được sử dụng",
            await oldTokenResponse.Content.ReadAsStringAsync(
                TestContext.Current.CancellationToken));

        using var oldPasswordResponse = await reset.Account.Client.SendAsync(
            HttpMethod.Post,
            "/Account/Login",
            formValues: new Dictionary<string, string>
            {
                ["Email"] = reset.Email,
                ["Password"] = TestPassword
            });
        Assert.Equal(System.Net.HttpStatusCode.OK, oldPasswordResponse.StatusCode);

        using var newPasswordResponse = await reset.Account.Client.SendAsync(
            HttpMethod.Post,
            "/Account/Login",
            formValues: new Dictionary<string, string>
            {
                ["Email"] = reset.Email,
                ["Password"] = NewTestPassword
            });
        Assert.Equal(
            System.Net.HttpStatusCode.Redirect,
            newPasswordResponse.StatusCode);
    }

    [Fact]
    public async Task InvalidAndMalformedResetTokensAreRejected()
    {
        using var reset = await CreatePasswordResetRequestAsync();
        var client = reset.Account.Client;
        var forgedToken = WebEncoders.Base64UrlEncode(
            Encoding.UTF8.GetBytes("not-an-identity-token"));

        foreach (var invalidCode in new[] { "not-base64-url!", forgedToken })
        {
            using var response = await client.SendAsync(
                HttpMethod.Post,
                "/Account/ResetPassword",
                formValues: new Dictionary<string, string>
                {
                    ["Email"] = reset.Email,
                    ["Code"] = invalidCode,
                    ["Password"] = NewTestPassword,
                    ["ConfirmPassword"] = NewTestPassword
                });
            Assert.Equal(System.Net.HttpStatusCode.OK, response.StatusCode);
            Assert.Contains(
                "không hợp lệ, đã hết hạn hoặc đã được sử dụng",
                await response.Content.ReadAsStringAsync(
                    TestContext.Current.CancellationToken));
        }

        using var oldPasswordResponse = await client.SendAsync(
            HttpMethod.Post,
            "/Account/Login",
            formValues: new Dictionary<string, string>
            {
                ["Email"] = reset.Email,
                ["Password"] = TestPassword
            });
        Assert.Equal(System.Net.HttpStatusCode.Redirect, oldPasswordResponse.StatusCode);
    }

    [Fact]
    public async Task ExpiredResetTokenIsRejected()
    {
        using var reset = await CreatePasswordResetRequestAsync();
        await Task.Delay(
            TimeSpan.FromMilliseconds(5200),
            TestContext.Current.CancellationToken);

        using var response = await reset.Account.Client.SendAsync(
            HttpMethod.Post,
            "/Account/ResetPassword",
            formValues: new Dictionary<string, string>
            {
                ["Email"] = reset.Email,
                ["Code"] = reset.Code,
                ["Password"] = NewTestPassword,
                ["ConfirmPassword"] = NewTestPassword
            });
        Assert.Equal(System.Net.HttpStatusCode.OK, response.StatusCode);
        Assert.Contains(
            "không hợp lệ, đã hết hạn hoặc đã được sử dụng",
            await response.Content.ReadAsStringAsync(
                TestContext.Current.CancellationToken));

        using var oldPasswordResponse = await reset.Account.Client.SendAsync(
            HttpMethod.Post,
            "/Account/Login",
            formValues: new Dictionary<string, string>
            {
                ["Email"] = reset.Email,
                ["Password"] = TestPassword
            });
        Assert.Equal(System.Net.HttpStatusCode.Redirect, oldPasswordResponse.StatusCode);
    }

    [Fact]
    public async Task ResetPasswordEnforcesPasswordPolicyAndAntiforgery()
    {
        using var reset = await CreatePasswordResetRequestAsync();

        using var mismatchResponse = await reset.Account.Client.SendAsync(
            HttpMethod.Post,
            "/Account/ResetPassword",
            formValues: new Dictionary<string, string>
            {
                ["Email"] = reset.Email,
                ["Code"] = reset.Code,
                ["Password"] = NewTestPassword,
                ["ConfirmPassword"] = "DifferentPassword123!"
            });
        Assert.Equal(System.Net.HttpStatusCode.OK, mismatchResponse.StatusCode);
        var mismatchContent = System.Net.WebUtility.HtmlDecode(
            await mismatchResponse.Content.ReadAsStringAsync(
                TestContext.Current.CancellationToken));
        Assert.Contains(
            "Mật khẩu xác nhận không khớp",
            mismatchContent);

        using var weakPasswordResponse = await reset.Account.Client.SendAsync(
            HttpMethod.Post,
            "/Account/ResetPassword",
            formValues: new Dictionary<string, string>
            {
                ["Email"] = reset.Email,
                ["Code"] = reset.Code,
                ["Password"] = "short",
                ["ConfirmPassword"] = "short"
            });
        Assert.Equal(System.Net.HttpStatusCode.OK, weakPasswordResponse.StatusCode);
        Assert.Contains(
            "Password",
            await weakPasswordResponse.Content.ReadAsStringAsync(
                TestContext.Current.CancellationToken));

        await _factory.InitializeDatabaseAsync();
        using var clientWithoutToken = _factory.CreateClient(
            new Microsoft.AspNetCore.Mvc.Testing.WebApplicationFactoryClientOptions
            {
                BaseAddress = new Uri("https://localhost"),
                AllowAutoRedirect = false
            });
        using var forgotResponse = await clientWithoutToken.PostAsync(
            "/Account/ForgotPassword",
            new FormUrlEncodedContent(
                new Dictionary<string, string>
                {
                    ["Email"] = reset.Email
                }),
            TestContext.Current.CancellationToken);
        using var resetResponse = await clientWithoutToken.PostAsync(
            "/Account/ResetPassword",
            new FormUrlEncodedContent(
                new Dictionary<string, string>
                {
                    ["Email"] = reset.Email,
                    ["Code"] = reset.Code,
                    ["Password"] = NewTestPassword,
                    ["ConfirmPassword"] = NewTestPassword
                }),
            TestContext.Current.CancellationToken);
        Assert.Equal(System.Net.HttpStatusCode.BadRequest, forgotResponse.StatusCode);
        Assert.Equal(System.Net.HttpStatusCode.BadRequest, resetResponse.StatusCode);
    }

    [Fact]
    public async Task RegistrationCreatesUnconfirmedUserAndSendsConfirmation()
    {
        var email = NewEmail();
        using var registration = await RegisterAsync(email);

        var deliveries = _factory.EmailSender.Deliveries
            .Where(delivery => delivery.RecipientEmail == email)
            .ToArray();
        Assert.Single(deliveries);
        Assert.Contains("/Account/ConfirmEmail?", deliveries[0].ConfirmationUrl);
        AssertCanonicalHttpsUrl(deliveries[0].ConfirmationUrl);
        await AssertUserEmailConfirmedAsync(email, expected: false);
    }

    [Fact]
    public async Task UnlistedHostIsRejectedBeforeRegistrationEmailIsGenerated()
    {
        await _factory.InitializeDatabaseAsync();
        _factory.EmailSender.Clear();
        using var client = await TestMvcClient.CreateAsync(_factory, role: null);

        using var response = await client.SendAsync(
            HttpMethod.Post,
            "/Account/Register",
            formValues: new Dictionary<string, string>
            {
                ["Email"] = NewEmail(),
                ["Password"] = TestPassword,
                ["ConfirmPassword"] = TestPassword
            },
            hostHeader: "attacker.example.test");

        Assert.Equal(System.Net.HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Empty(_factory.EmailSender.Deliveries);
    }

    [Fact]
    public async Task UnconfirmedAccountCannotSignIn()
    {
        var email = NewEmail();
        using var registration = await RegisterAsync(email);

        using var response = await registration.Client.SendAsync(
            HttpMethod.Post,
            "/Account/Login",
            formValues: new Dictionary<string, string>
            {
                ["Email"] = email,
                ["Password"] = TestPassword
            });

        Assert.Equal(System.Net.HttpStatusCode.OK, response.StatusCode);
        var content = await response.Content.ReadAsStringAsync(
            TestContext.Current.CancellationToken);
        Assert.Contains("Đăng nhập", content);
        Assert.False(response.Headers.TryGetValues("Set-Cookie", out var cookies) &&
            cookies.Any(cookie => cookie.Contains(
                "Identity.Application",
                StringComparison.Ordinal)));
    }

    [Fact]
    public async Task ValidConfirmationEnablesEmailAndSignIn()
    {
        var email = NewEmail();
        using var registration = await RegisterAsync(email);
        var client = registration.Client;
        var delivery = GetDelivery(email, occurrence: 0);

        using var confirmationResponse = await client.SendAsync(
            HttpMethod.Get,
            new Uri(delivery.ConfirmationUrl).PathAndQuery);
        Assert.Equal(
            System.Net.HttpStatusCode.OK,
            confirmationResponse.StatusCode);
        var confirmationContent =
            await confirmationResponse.Content.ReadAsStringAsync(
                TestContext.Current.CancellationToken);
        Assert.Contains("Email đã được xác nhận", confirmationContent);
        Assert.DoesNotContain("code=", confirmationContent);
        await AssertUserEmailConfirmedAsync(email, expected: true);

        using var loginResponse = await client.SendAsync(
            HttpMethod.Post,
            "/Account/Login",
            formValues: new Dictionary<string, string>
            {
                ["Email"] = email,
                ["Password"] = TestPassword
            });
        Assert.Equal(
            System.Net.HttpStatusCode.Redirect,
            loginResponse.StatusCode);
        var loginLocation = loginResponse.Headers.Location
            ?? throw new InvalidOperationException(
                "The successful login response did not include a redirect location.");
        Assert.Equal(
            "/",
            new Uri(new Uri("https://localhost"), loginLocation).AbsolutePath);

        using var authenticatedListResponse = await client.SendAsync(
            HttpMethod.Get,
            "/Student");
        Assert.Equal(
            System.Net.HttpStatusCode.OK,
            authenticatedListResponse.StatusCode);

        await client.RefreshRequestTokenAsync("/Home/Index");
        using var logoutResponse = await client.SendAsync(
            HttpMethod.Post,
            "/Account/Logout");
        Assert.Equal(
            System.Net.HttpStatusCode.Redirect,
            logoutResponse.StatusCode);

        using var anonymousListResponse = await client.SendAsync(
            HttpMethod.Get,
            "/Student");
        Assert.Equal(
            System.Net.HttpStatusCode.Redirect,
            anonymousListResponse.StatusCode);
        Assert.Equal(
            "/Account/Login",
            anonymousListResponse.Headers.Location?.AbsolutePath);
    }

    [Fact]
    public async Task InvalidConfirmationTokenDoesNotConfirmAccount()
    {
        var email = NewEmail();
        using var registration = await RegisterAsync(email);
        var client = registration.Client;
        var delivery = GetDelivery(email, occurrence: 0);
        var originalUri = new Uri(delivery.ConfirmationUrl);
        var query = QueryHelpers.ParseQuery(originalUri.Query);
        var invalidCode = WebEncoders.Base64UrlEncode(
            Encoding.UTF8.GetBytes("invalid-confirmation-token"));
        var invalidUrl = $"{originalUri.AbsolutePath}?userId=" +
            $"{Uri.EscapeDataString(query["userId"].ToString())}&code=" +
            Uri.EscapeDataString(invalidCode);

        using var response = await client.SendAsync(HttpMethod.Get, invalidUrl);
        Assert.Equal(System.Net.HttpStatusCode.OK, response.StatusCode);
        var content = await response.Content.ReadAsStringAsync(
            TestContext.Current.CancellationToken);
        Assert.Contains("Không thể xác nhận email", content);
        await AssertUserEmailConfirmedAsync(email, expected: false);
    }

    [Fact]
    public async Task ExpiredConfirmationTokenIsRejected()
    {
        var email = NewEmail();
        using var registration = await RegisterAsync(email);
        var client = registration.Client;
        var delivery = GetDelivery(email, occurrence: 0);
        await Task.Delay(TimeSpan.FromMilliseconds(5200),
            TestContext.Current.CancellationToken);

        using var response = await client.SendAsync(
            HttpMethod.Get,
            new Uri(delivery.ConfirmationUrl).PathAndQuery);
        Assert.Equal(System.Net.HttpStatusCode.OK, response.StatusCode);
        var content = await response.Content.ReadAsStringAsync(
            TestContext.Current.CancellationToken);
        Assert.Contains("Không thể xác nhận email", content);
        await AssertUserEmailConfirmedAsync(email, expected: false);
    }

    [Fact]
    public async Task FailedEmailDeliveryKeepsAccountUnconfirmedAndResponseGeneric()
    {
        var email = NewEmail();
        using var registration = await RegisterAsync(
            email,
            AccountEmailDeliveryStatus.Failed);
        var responseBody = registration.Content;

        Assert.Contains("Nếu yêu cầu đăng ký hợp lệ", responseBody);
        Assert.DoesNotContain(email, responseBody);
        Assert.DoesNotContain("code=", responseBody);
        Assert.DoesNotContain("test-only-placeholder", responseBody);
        Assert.Single(
            _factory.EmailSender.Deliveries,
            delivery => delivery.RecipientEmail == email);
        await AssertUserEmailConfirmedAsync(email, expected: false);
    }

    [Fact]
    public async Task ResendCreatesANewConfirmationToken()
    {
        var email = NewEmail();
        using var registration = await RegisterAsync(email);
        var client = registration.Client;
        var firstDelivery = GetDelivery(email, occurrence: 0);

        using var response = await client.SendAsync(
            HttpMethod.Post,
            "/Account/ResendConfirmation",
            formValues: new Dictionary<string, string> { ["Email"] = email });
        Assert.Equal(System.Net.HttpStatusCode.OK, response.StatusCode);
        Assert.Contains(
            "Nếu yêu cầu đăng ký hợp lệ",
            await response.Content.ReadAsStringAsync(
                TestContext.Current.CancellationToken));

        var secondDelivery = GetDelivery(email, occurrence: 1);
        AssertCanonicalHttpsUrl(firstDelivery.ConfirmationUrl);
        AssertCanonicalHttpsUrl(secondDelivery.ConfirmationUrl);
        Assert.NotEqual(
            GetConfirmationCode(firstDelivery.ConfirmationUrl),
            GetConfirmationCode(secondDelivery.ConfirmationUrl));
        await AssertUserEmailConfirmedAsync(email, expected: false);
    }

    [Fact]
    public async Task ResendRateLimitAndUnknownEmailUseSamePublicResponse()
    {
        var email = NewEmail();
        using var client = await TestMvcClient.CreateAsync(_factory, role: null);

        using var firstResponse = await client.SendAsync(
            HttpMethod.Post,
            "/Account/ResendConfirmation",
            formValues: new Dictionary<string, string>
            {
                ["Email"] = "missing-" + email
            });
        using var secondResponse = await client.SendAsync(
            HttpMethod.Post,
            "/Account/ResendConfirmation",
            formValues: new Dictionary<string, string> { ["Email"] = email });

        Assert.Equal(System.Net.HttpStatusCode.OK, firstResponse.StatusCode);
        Assert.Equal(System.Net.HttpStatusCode.OK, secondResponse.StatusCode);
        Assert.Equal(
            await firstResponse.Content.ReadAsStringAsync(
                TestContext.Current.CancellationToken),
            await secondResponse.Content.ReadAsStringAsync(
                TestContext.Current.CancellationToken));
        Assert.DoesNotContain(
            _factory.EmailSender.Deliveries,
            delivery => delivery.RecipientEmail == email);
    }

    [Fact]
    public async Task ResendRequiresAntiforgeryAndValidEmail()
    {
        await _factory.InitializeDatabaseAsync();
        _factory.EmailSender.Clear();
        using var client = _factory.CreateClient(
            new Microsoft.AspNetCore.Mvc.Testing.WebApplicationFactoryClientOptions
            {
                BaseAddress = new Uri("https://localhost"),
                AllowAutoRedirect = false
            });

        using var response = await client.PostAsync(
            "/Account/ResendConfirmation",
            new FormUrlEncodedContent(
                new Dictionary<string, string> { ["Email"] = "not-an-email" }),
            TestContext.Current.CancellationToken);
        Assert.Equal(
            System.Net.HttpStatusCode.BadRequest,
            response.StatusCode);

        using var validClient = await TestMvcClient.CreateAsync(
            _factory,
            role: null);
        using var invalidModelResponse = await validClient.SendAsync(
            HttpMethod.Post,
            "/Account/ResendConfirmation",
            formValues: new Dictionary<string, string>
            {
                ["Email"] = "not-an-email"
            });
        Assert.Equal(System.Net.HttpStatusCode.OK, invalidModelResponse.StatusCode);
        var content = await invalidModelResponse.Content.ReadAsStringAsync(
            TestContext.Current.CancellationToken);
        Assert.Contains("field-validation-error", content);
        Assert.DoesNotContain(
            _factory.EmailSender.Deliveries,
            delivery => delivery.RecipientEmail == "not-an-email");
    }

    private const string TestPassword = "TestPassword123!";
    private const string NewTestPassword = "UpdatedPassword123!";

    private async Task<RegistrationResult> RegisterAsync(
        string email,
        AccountEmailDeliveryStatus deliveryStatus =
            AccountEmailDeliveryStatus.Sent)
    {
        await _factory.InitializeDatabaseAsync();
        _factory.EmailSender.Clear();
        _factory.EmailSender.NextStatus = deliveryStatus;
        var client = await TestMvcClient.CreateAsync(_factory, role: null);

        try
        {
            using var response = await client.SendAsync(
                HttpMethod.Post,
                "/Account/Register",
                formValues: new Dictionary<string, string>
                {
                    ["Email"] = email,
                    ["Password"] = TestPassword,
                    ["ConfirmPassword"] = TestPassword
                });
            Assert.Equal(System.Net.HttpStatusCode.OK, response.StatusCode);

            var content = await response.Content.ReadAsStringAsync(
                TestContext.Current.CancellationToken);
            return new RegistrationResult(client, content);
        }
        catch
        {
            client.Dispose();
            throw;
        }
    }

    private async Task<PasswordResetContext> CreatePasswordResetRequestAsync()
    {
        var email = NewEmail();
        var registration = await RegisterAsync(email);

        try
        {
            var confirmation = GetDelivery(email, occurrence: 0);
            using var confirmationResponse = await registration.Client.SendAsync(
                HttpMethod.Get,
                new Uri(confirmation.ConfirmationUrl).PathAndQuery);
            Assert.Equal(
                System.Net.HttpStatusCode.OK,
                confirmationResponse.StatusCode);

            _factory.EmailSender.Clear();
            using var forgotPasswordResponse =
                await registration.Client.SendAsync(
                    HttpMethod.Post,
                    "/Account/ForgotPassword",
                    formValues: new Dictionary<string, string>
                    {
                        ["Email"] = email
                    });
            Assert.Equal(
                System.Net.HttpStatusCode.Redirect,
                forgotPasswordResponse.StatusCode);

            var delivery = Assert.Single(
                _factory.EmailSender.PasswordResetDeliveries);
            var resetLink = new Uri(delivery.PasswordResetUrl);
            var code = QueryHelpers.ParseQuery(resetLink.Query)["code"].ToString();
            return new PasswordResetContext(
                registration,
                email,
                code,
                delivery.PasswordResetUrl);
        }
        catch
        {
            registration.Dispose();
            throw;
        }
    }

    private CapturedConfirmationEmail GetDelivery(
        string email,
        int occurrence)
    {
        return _factory.EmailSender.Deliveries
            .Where(delivery => delivery.RecipientEmail == email)
            .ElementAt(occurrence);
    }

    private async Task AssertUserEmailConfirmedAsync(
        string email,
        bool expected)
    {
        await using var scope = _factory.Services.CreateAsyncScope();
        var userManager = scope.ServiceProvider
            .GetRequiredService<UserManager<ApplicationUser>>();
        var user = await userManager.FindByEmailAsync(email);
        Assert.NotNull(user);
        Assert.Equal(expected, user.EmailConfirmed);
    }

    private async Task AssertUserHasRoleAsync(string email, string expectedRole)
    {
        await using var scope = _factory.Services.CreateAsyncScope();
        var userManager = scope.ServiceProvider
            .GetRequiredService<UserManager<ApplicationUser>>();
        var user = await userManager.FindByEmailAsync(email);
        Assert.NotNull(user);
        var roles = await userManager.GetRolesAsync(user);
        Assert.Contains(expectedRole, roles);
        Assert.DoesNotContain("Admin", roles);
    }

    private static string GetConfirmationCode(string confirmationUrl)
    {
        var uri = new Uri(confirmationUrl);
        return QueryHelpers.ParseQuery(uri.Query)["code"].ToString();
    }

    private static void AssertCanonicalHttpsUrl(string url)
    {
        var uri = new Uri(url, UriKind.Absolute);
        Assert.Equal(Uri.UriSchemeHttps, uri.Scheme);
        Assert.Equal(CanonicalOrigin, uri.GetLeftPart(UriPartial.Authority));
    }

    private static string NewEmail()
    {
        return $"account-{Guid.NewGuid():N}@example.test";
    }

    private sealed record RegistrationResult(
        TestMvcClient Client,
        string Content) : IDisposable
    {
        public void Dispose()
        {
            Client.Dispose();
        }
    }

    private sealed record PasswordResetContext(
        RegistrationResult Account,
        string Email,
        string Code,
        string PasswordResetUrl) : IDisposable
    {
        public void Dispose()
        {
            Account.Dispose();
        }
    }
}
