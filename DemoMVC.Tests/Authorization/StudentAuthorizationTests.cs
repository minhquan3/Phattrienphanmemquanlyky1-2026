using DemoMVC.Tests.Infrastructure;
using Xunit;

namespace DemoMVC.Tests.Authorization;

public sealed class StudentAuthorizationTests
    : IClassFixture<DemoMvcWebApplicationFactory>
{
    private static readonly Dictionary<string, string> ValidStudent =
        new Dictionary<string, string>
        {
            ["Fullname"] = "Test Student",
            ["Address"] = "Test Address",
            ["Email"] = "student@example.test",
            ["Age"] = "20",
            ["University"] = "Test University"
        };

    private static readonly Endpoint[] ReadEndpoints =
    [
        new(HttpMethod.Get, "/Student?keyword=Test&departmentId=2&page=2&pageSize=5"),
        new(HttpMethod.Get, "/Student/Details/1", Ajax: true)
    ];

    private static readonly Endpoint[] MutationEndpoints =
    [
        new(HttpMethod.Get, "/Student/Create", Ajax: true),
        new(HttpMethod.Post, "/Student/Create", ValidStudent, Ajax: true),
        new(HttpMethod.Get, "/Student/Edit/1", Ajax: true),
        new(HttpMethod.Post, "/Student/Edit/1", new Dictionary<string, string>
        {
            ["Id"] = "1",
            ["Fullname"] = "Test Student",
            ["Address"] = "Test Address",
            ["Email"] = "student@example.test",
            ["Age"] = "20",
            ["University"] = "Test University"
        }, Ajax: true),
        new(HttpMethod.Get, "/Student/Delete/1", Ajax: true),
        new(HttpMethod.Post, "/Student/DeleteConfirmed/1",
            new Dictionary<string, string> { ["id"] = "1" },
            Ajax: true)
    ];

    private readonly DemoMvcWebApplicationFactory _factory;

    public StudentAuthorizationTests(DemoMvcWebApplicationFactory factory)
    {
        _factory = factory;
    }

    [Fact]
    public async Task AnonymousStudentRequestsRequireAuthentication()
    {
        using var client = await TestMvcClient.CreateAsync(_factory, role: null);

        using var browserResponse = await client.SendAsync(
            HttpMethod.Get,
            "/Student/Index");
        Assert.Equal(
            System.Net.HttpStatusCode.Redirect,
            browserResponse.StatusCode);
        Assert.Equal(
            "/Account/Login",
            browserResponse.Headers.Location?.AbsolutePath);

        using var ajaxResponse = await client.SendAsync(
            HttpMethod.Get,
            "/Student/Details/1",
            ajax: true);
        Assert.Equal(
            System.Net.HttpStatusCode.Unauthorized,
            ajaxResponse.StatusCode);
        Assert.Null(ajaxResponse.Headers.Location);
        var ajaxBody = await ajaxResponse.Content.ReadAsStringAsync(
            TestContext.Current.CancellationToken);
        Assert.DoesNotContain("Đăng nhập", ajaxBody);
    }

    [Fact]
    public async Task UserCanReachStudentListAndDetailsButDatabaseIsBlocked()
    {
        using var client = await TestMvcClient.CreateAsync(_factory, "User");

        using var listResponse = await client.SendAsync(
            HttpMethod.Get,
            "/Student?keyword=Test&departmentId=2&page=2&pageSize=5");
        await AssertDatabaseGuardBlockedAsync(listResponse, "GET /Student");

        using var detailsResponse = await client.SendAsync(
            HttpMethod.Get,
            "/Student/Details/1",
            ajax: true);
        await AssertDatabaseGuardBlockedAsync(
            detailsResponse,
            "GET /Student/Details/1");
    }

    [Theory]
    [InlineData("Admin")]
    [InlineData("Manager")]
    public async Task AdminAndManagerCanReachStudentReadAndCrudEndpoints(
        string role)
    {
        using var client = await TestMvcClient.CreateAsync(_factory, role);

        foreach (var endpoint in ReadEndpoints.Concat(MutationEndpoints))
        {
            using var response = await client.SendAsync(
                endpoint.Method,
                endpoint.Path,
                ajax: endpoint.Ajax,
                formValues: endpoint.FormValues);

            await AssertDatabaseGuardBlockedAsync(
                response,
                $"{endpoint.Method} {endpoint.Path}");
        }
    }

    [Fact]
    public async Task UserCannotReachStudentCrudEndpointsThroughBrowserOrAjax()
    {
        using var client = await TestMvcClient.CreateAsync(_factory, "User");

        foreach (var endpoint in MutationEndpoints)
        {
            using var browserResponse = await client.SendAsync(
                endpoint.Method,
                endpoint.Path,
                formValues: endpoint.FormValues);
            Assert.Equal(
                System.Net.HttpStatusCode.Redirect,
                browserResponse.StatusCode);
            Assert.Equal(
                "/Account/AccessDenied",
                browserResponse.Headers.Location?.AbsolutePath);

            using var ajaxResponse = await client.SendAsync(
                endpoint.Method,
                endpoint.Path,
                ajax: true,
                formValues: endpoint.FormValues);
            Assert.Equal(
                System.Net.HttpStatusCode.Forbidden,
                ajaxResponse.StatusCode);
            Assert.Null(ajaxResponse.Headers.Location);
            var ajaxBody = await ajaxResponse.Content.ReadAsStringAsync(
                TestContext.Current.CancellationToken);
            Assert.DoesNotContain("Truy cập bị từ chối", ajaxBody);
        }
    }

    private static async Task AssertDatabaseGuardBlockedAsync(
        HttpResponseMessage response,
        string request)
    {
        var body = await response.Content.ReadAsStringAsync(
            TestContext.Current.CancellationToken);
        Assert.True(
            (int)response.StatusCode == 418,
            $"{request} returned {(int)response.StatusCode}. Response: {body}");
        Assert.True(
            response.Headers.TryGetValues(
                "X-Test-Database-Guard",
                out var values));
        Assert.Contains("blocked", values);
    }

    private sealed record Endpoint(
        HttpMethod Method,
        string Path,
        IDictionary<string, string>? FormValues = null,
        bool Ajax = false);
}
