using System.Security.Claims;
using System.Net;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace DemoMVC.Tests.Infrastructure;

public sealed class TestMvcClient : IDisposable
{
    private readonly HttpClient _client;

    private TestMvcClient(HttpClient client, string requestToken)
    {
        _client = client;
        RequestToken = requestToken;
    }

    public string RequestToken { get; private set; }

    public async Task RefreshRequestTokenAsync(string path)
    {
        using var response = await _client.GetAsync(
            path,
            TestContext.Current.CancellationToken);
        response.EnsureSuccessStatusCode();

        var html = await response.Content.ReadAsStringAsync(
            TestContext.Current.CancellationToken);
        RequestToken = ExtractRequestToken(html);
    }

    public static async Task<TestMvcClient> CreateAsync(
        WebApplicationFactory<DemoMVC.Controllers.HomeController> factory,
        string? role)
    {
        var client = factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            BaseAddress = new Uri("https://localhost"),
            AllowAutoRedirect = false
        });

        using var scope = factory.Services.CreateScope();
        var context = new DefaultHttpContext
        {
            RequestServices = scope.ServiceProvider
        };
        context.Request.Scheme = "https";
        context.Request.Host = new HostString("localhost");

        if (role is not null)
        {
            var claims = new[]
            {
                new Claim(ClaimTypes.NameIdentifier, "authorization-test-user"),
                new Claim(ClaimTypes.Name, "authorization-test-user"),
                new Claim(ClaimTypes.Role, role)
            };
            var identity = new ClaimsIdentity(
                claims,
                IdentityConstants.ApplicationScheme,
                ClaimTypes.Name,
                ClaimTypes.Role);

            await context.SignInAsync(
                IdentityConstants.ApplicationScheme,
                new ClaimsPrincipal(identity));
        }

        var cookieValues = context.Response.Headers.SetCookie
            .Select(value => value?.Split(';', 2)[0])
            .Where(value => !string.IsNullOrWhiteSpace(value))
            .ToArray();

        if (cookieValues.Length > 0)
        {
            client.DefaultRequestHeaders.TryAddWithoutValidation(
                "Cookie",
                string.Join("; ", cookieValues));
        }

        var tokenPage = role is null ? "/Account/Register" : "/Home/Index";
        using var response = await client.GetAsync(
            tokenPage,
            TestContext.Current.CancellationToken);
        response.EnsureSuccessStatusCode();

        var html = await response.Content.ReadAsStringAsync(
            TestContext.Current.CancellationToken);
        var requestToken = ExtractRequestToken(html);
        var antiforgeryCookies = response.Headers.TryGetValues(
            "Set-Cookie",
            out var setCookieHeaders)
            ? setCookieHeaders
                .Select(value => value.Split(';', 2)[0])
                .ToArray()
            : Array.Empty<string>();

        client.DefaultRequestHeaders.Remove("Cookie");
        client.DefaultRequestHeaders.TryAddWithoutValidation(
            "Cookie",
            string.Join("; ", cookieValues.Concat(antiforgeryCookies)));

        return new TestMvcClient(client, requestToken);
    }

    private static string ExtractRequestToken(string html)
    {
        var tokenMatch = Regex.Match(
            html,
            "<input[^>]*name=\"__RequestVerificationToken\"[^>]*value=\"([^\"]+)\"");
        if (!tokenMatch.Success)
        {
            throw new InvalidOperationException(
                "The test host did not render an antiforgery request token.");
        }

        return WebUtility.HtmlDecode(tokenMatch.Groups[1].Value);
    }

    public Task<HttpResponseMessage> SendAsync(
        HttpMethod method,
        string path,
        bool ajax = false,
        IDictionary<string, string>? formValues = null,
        string? hostHeader = null)
    {
        var request = new HttpRequestMessage(method, path);

        if (hostHeader is not null)
        {
            request.Headers.Host = hostHeader;
        }

        if (ajax)
        {
            request.Headers.Add("X-Requested-With", "XMLHttpRequest");
        }

        if (method == HttpMethod.Post)
        {
            var values = formValues is null
                ? new Dictionary<string, string>()
                : new Dictionary<string, string>(formValues);
            values["__RequestVerificationToken"] = RequestToken;
            request.Content = new FormUrlEncodedContent(values);
        }

        return _client.SendAsync(request, TestContext.Current.CancellationToken);
    }

    public void Dispose()
    {
        _client.Dispose();
    }
}
