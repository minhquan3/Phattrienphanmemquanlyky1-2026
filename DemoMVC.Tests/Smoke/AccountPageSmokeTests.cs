using DemoMVC.Data;
using DemoMVC.Tests.Infrastructure;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace DemoMVC.Tests.Smoke;

public sealed class AccountPageSmokeTests
    : IClassFixture<DemoMvcWebApplicationFactory>
{
    private readonly DemoMvcWebApplicationFactory _factory;

    public AccountPageSmokeTests(DemoMvcWebApplicationFactory factory)
    {
        _factory = factory;
    }

    [Fact]
    public async Task RegisterPage_RendersWithoutDatabaseAccess()
    {
        using var client = _factory.CreateClient(
            new WebApplicationFactoryClientOptions
            {
                BaseAddress = new Uri("https://localhost")
            });

        using var response = await client.GetAsync(
            "/Account/Register",
            TestContext.Current.CancellationToken);
        var content = await response.Content.ReadAsStringAsync(
            TestContext.Current.CancellationToken);

        Assert.Equal(System.Net.HttpStatusCode.OK, response.StatusCode);
        Assert.Contains("Đăng ký tài khoản", content);
    }

    [Fact]
    public void TestHost_DisablesSeederAndUsesSentinelDatabase()
    {
        var configuration = _factory.Services
            .GetRequiredService<IConfiguration>();

        Assert.False(configuration.GetValue<bool>("IdentitySeed:Enabled"));

        using var scope = _factory.Services.CreateScope();
        var dbContext = scope.ServiceProvider
            .GetRequiredService<ApplicationDbContext>();

        Assert.Equal(
            "NoDatabaseAccess",
            dbContext.Database.GetDbConnection().Database);
    }

    [Fact]
    public async Task DatabaseGuard_BlocksConnectionBeforeItOpens()
    {
        using var scope = _factory.Services.CreateScope();
        var dbContext = scope.ServiceProvider
            .GetRequiredService<ApplicationDbContext>();

        var exception = await Assert.ThrowsAsync<NoDatabaseAccessException>(
            () => dbContext.Database.OpenConnectionAsync(
                TestContext.Current.CancellationToken));

        Assert.Equal(
            "Database access is disabled for this test host.",
            exception.Message);
    }
}
