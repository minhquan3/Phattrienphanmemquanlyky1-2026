using DemoMVC.Tests.Infrastructure;
using Xunit;

namespace DemoMVC.Tests.Authorization;

public sealed class DepartmentAuthorizationTests
    : IClassFixture<DemoMvcWebApplicationFactory>
{
    private static readonly Dictionary<string, string> ValidDepartment =
        new()
        {
            ["DepartmentName"] = "Test Department",
            ["Description"] = "Authorization test"
        };

    private static readonly Endpoint[] ReadEndpoints =
    [
        new(HttpMethod.Get, "/Departments?searchTerm=Test&page=2&pageSize=5"),
        new(HttpMethod.Get, "/Departments/Details/1", Ajax: true)
    ];

    private static readonly Endpoint[] MutationEndpoints =
    [
        new(HttpMethod.Get, "/Departments/Create", Ajax: true),
        new(HttpMethod.Post, "/Departments/Create", ValidDepartment, Ajax: true),
        new(HttpMethod.Get, "/Departments/Edit/1", Ajax: true),
        new(HttpMethod.Post, "/Departments/Edit/1", new Dictionary<string, string>
        {
            ["DepartmentId"] = "1",
            ["DepartmentName"] = "Test Department",
            ["Description"] = "Authorization test"
        }, Ajax: true),
        new(HttpMethod.Get, "/Departments/Delete/1", Ajax: true),
        new(HttpMethod.Post, "/Departments/DeleteConfirmed/1",
            new Dictionary<string, string> { ["id"] = "1" },
            Ajax: true)
    ];

    private readonly DemoMvcWebApplicationFactory _factory;

    public DepartmentAuthorizationTests(DemoMvcWebApplicationFactory factory)
    {
        _factory = factory;
    }

    [Fact]
    public async Task AnonymousDepartmentRequestsRequireAuthentication()
    {
        using var client = await TestMvcClient.CreateAsync(_factory, role: null);

        using var browserResponse = await client.SendAsync(
            HttpMethod.Get,
            "/Departments");
        Assert.Equal(
            System.Net.HttpStatusCode.Redirect,
            browserResponse.StatusCode);
        Assert.Equal(
            "/Account/Login",
            browserResponse.Headers.Location?.AbsolutePath);

        using var ajaxResponse = await client.SendAsync(
            HttpMethod.Get,
            "/Departments/Details/1",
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
    public async Task UserCanReachDepartmentListAndDetailsButDatabaseIsBlocked()
    {
        using var client = await TestMvcClient.CreateAsync(_factory, "User");

        foreach (var endpoint in ReadEndpoints)
        {
            using var response = await client.SendAsync(
                endpoint.Method,
                endpoint.Path,
                ajax: endpoint.Ajax);
            await AssertDatabaseGuardBlockedAsync(
                response,
                $"{endpoint.Method} {endpoint.Path}");
        }
    }

    [Theory]
    [InlineData("Admin")]
    [InlineData("Manager")]
    public async Task AdminAndManagerCanReachDepartmentReadAndCrudEndpoints(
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

            if (endpoint.Method == HttpMethod.Get &&
                endpoint.Path == "/Departments/Create")
            {
                Assert.Equal(
                    System.Net.HttpStatusCode.OK,
                    response.StatusCode);
                continue;
            }

            await AssertDatabaseGuardBlockedAsync(
                response,
                $"{endpoint.Method} {endpoint.Path}");
        }
    }

    [Fact]
    public async Task UserCannotReachDepartmentCrudEndpointsThroughBrowserOrAjax()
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

    [Fact]
    public async Task BrowserForbiddenRedirectsToRenderedAccessDeniedPage()
    {
        using var client = await TestMvcClient.CreateAsync(_factory, "User");

        using var redirectResponse = await client.SendAsync(
            HttpMethod.Get,
            "/Student/Create");
        Assert.Equal(
            System.Net.HttpStatusCode.Redirect,
            redirectResponse.StatusCode);
        Assert.Equal(
            "/Account/AccessDenied",
            redirectResponse.Headers.Location?.AbsolutePath);

        using var response = await client.SendAsync(
            HttpMethod.Get,
            redirectResponse.Headers.Location!.PathAndQuery);
        Assert.Equal(System.Net.HttpStatusCode.OK, response.StatusCode);

        var content = await response.Content.ReadAsStringAsync(
            TestContext.Current.CancellationToken);
        Assert.Contains("Bạn không có quyền truy cập", content);
        Assert.Contains("Về trang chủ", content);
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
