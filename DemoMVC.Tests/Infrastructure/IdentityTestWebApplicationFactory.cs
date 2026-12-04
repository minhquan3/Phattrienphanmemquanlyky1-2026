using DemoMVC.Controllers;
using DemoMVC.Data;
using DemoMVC.Services;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace DemoMVC.Tests.Infrastructure;

public sealed class IdentityTestWebApplicationFactory
    : WebApplicationFactory<HomeController>
{
    private readonly SqliteConnection _connection =
        new("Data Source=:memory:");

    public IdentityTestWebApplicationFactory()
    {
        _connection.Open();
    }

    public CapturingAccountEmailSender EmailSender { get; } = new();
    public string? CanonicalOriginOverride { get; set; }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Testing");
        builder.ConfigureAppConfiguration((_, configuration) =>
        {
            configuration.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ConnectionStrings:DefaultConnection"] =
                    "Data Source=:memory:",
                ["EmailLinks:CanonicalOrigin"] =
                    CanonicalOriginOverride ?? "https://localhost:7038",
                ["IdentitySeed:Enabled"] = "false",
                ["Email:FromAddress"] = "test-sender@example.test",
                ["Email:FromName"] = "DemoMVC Test",
                ["Email:Smtp:Host"] = "127.0.0.1",
                ["Email:Smtp:Port"] = "2525",
                ["Email:Smtp:Username"] = "test-user",
                ["Email:Smtp:Password"] = "test-only-placeholder",
                ["Email:Smtp:SecurityMode"] = "StartTls"
            });
        });

        builder.ConfigureTestServices(services =>
        {
            services.AddDataProtection()
                .UseEphemeralDataProtectionProvider();
            services.Configure<DataProtectionTokenProviderOptions>(options =>
                options.TokenLifespan = TimeSpan.FromSeconds(5));

            services.RemoveAll<ApplicationDbContext>();
            services.RemoveAll<DbContextOptions<ApplicationDbContext>>();
            services.RemoveAll<IDbContextOptionsConfiguration<ApplicationDbContext>>();
            services.AddDbContext<ApplicationDbContext>(
                options => options.UseSqlite(_connection));

            services.RemoveAll<IAccountEmailSender>();
            services.AddSingleton<IAccountEmailSender>(EmailSender);
        });
    }

    public async Task InitializeDatabaseAsync()
    {
        await using var scope = Services.CreateAsyncScope();
        var dbContext = scope.ServiceProvider
            .GetRequiredService<ApplicationDbContext>();
        await dbContext.Database.EnsureCreatedAsync();

        var roleManager = scope.ServiceProvider
            .GetRequiredService<RoleManager<IdentityRole>>();
        if (!await roleManager.RoleExistsAsync("User"))
        {
            var result = await roleManager.CreateAsync(new IdentityRole("User"));
            if (!result.Succeeded)
            {
                throw new InvalidOperationException(
                    "Could not create the User role in the isolated test database.");
            }
        }
    }

    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);
        if (disposing)
        {
            _connection.Dispose();
        }
    }
}
