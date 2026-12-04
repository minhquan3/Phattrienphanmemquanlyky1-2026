using DemoMVC.Controllers;
using DemoMVC.Data;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace DemoMVC.Tests.Infrastructure;

public sealed class DemoMvcWebApplicationFactory
    : WebApplicationFactory<HomeController>
{
    private const string NoDatabaseConnectionString =
        "Data Source=127.0.0.1,1;Initial Catalog=NoDatabaseAccess;" +
        "Integrated Security=True;Encrypt=False;Connect Timeout=1;Pooling=False";

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Testing");
        builder.ConfigureLogging(logging => logging.ClearProviders());
        builder.ConfigureAppConfiguration((_, configuration) =>
        {
            configuration.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ConnectionStrings:DefaultConnection"] =
                    NoDatabaseConnectionString,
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
            services.AddScoped<DatabaseGuardExceptionFilter>();
            services.Configure<MvcOptions>(options =>
                options.Filters.AddService<DatabaseGuardExceptionFilter>());
            services.AddDataProtection()
                .UseEphemeralDataProtectionProvider();

            services.AddDbContext<ApplicationDbContext>(
                (_, options) => options.AddInterceptors(
                    NoDatabaseAccessGuard.Instance));
        });
    }
}
