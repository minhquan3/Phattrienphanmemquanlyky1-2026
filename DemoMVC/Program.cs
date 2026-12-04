using DemoMVC.Data;
using DemoMVC.Configuration;
using DemoMVC.Models;
using DemoMVC.Services;
using DemoMVC.Services.Authorization;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

var builder = WebApplication.CreateBuilder(args);
var canonicalOriginOptions = builder.Configuration
    .GetSection(CanonicalOriginOptions.SectionName)
    .Get<CanonicalOriginOptions>() ?? new CanonicalOriginOptions();
if (!canonicalOriginOptions.TryGetOrigin(
        builder.Environment.IsProduction(),
        out var canonicalOrigin))
{
    throw new InvalidOperationException(
        CanonicalOriginOptions.ValidationMessage);
}

builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
{
    ["AllowedHosts"] = canonicalOrigin!.IdnHost
});

// Add services to the container.
builder.Services.AddControllersWithViews();
builder.Services
    .AddOptions<CanonicalOriginOptions>()
    .Bind(builder.Configuration.GetSection(CanonicalOriginOptions.SectionName))
    .Validate(
        options => options.TryGetOrigin(
            builder.Environment.IsProduction(),
            out _),
        CanonicalOriginOptions.ValidationMessage)
    .ValidateOnStart();
builder.Services.AddSingleton(canonicalOrigin);
builder.Services.Configure<IdentitySeedOptions>(
    builder.Configuration.GetSection(IdentitySeedOptions.SectionName));
builder.Services.AddScoped<IdentitySeeder>();
builder.Services
    .AddOptions<EmailOptions>()
    .Bind(builder.Configuration.GetSection(EmailOptions.SectionName))
    .ValidateDataAnnotations()
    .ValidateOnStart();
builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddSingleton<ConfirmationEmailResendLimiter>();
builder.Services.AddSingleton<
    IMailKitSmtpClientFactory,
    MailKitSmtpClientFactory>();

// Cấu hình Entity Framework Core sử dụng SQL Server
builder.Services.AddDbContext<ApplicationDbContext>(options =>
    options.UseSqlServer(
        builder.Configuration.GetConnectionString("DefaultConnection")
    ));

builder.Services
    .AddIdentity<ApplicationUser, IdentityRole>(options =>
    {
        options.SignIn.RequireConfirmedEmail = true;
        options.Lockout.DefaultLockoutTimeSpan = TimeSpan.FromMinutes(5);
        options.Lockout.MaxFailedAccessAttempts = 5;
        options.Lockout.AllowedForNewUsers = true;
    })
    .AddEntityFrameworkStores<ApplicationDbContext>()
    .AddDefaultTokenProviders();

builder.Services.AddAuthorization(options =>
{
    options.FallbackPolicy = new AuthorizationPolicyBuilder()
        .RequireAuthenticatedUser()
        .RequireAssertion(_ => false)
        .Build();
});
builder.Services.AddSingleton<IAuthorizationPolicyProvider, PermissionPolicyProvider>();
builder.Services.AddScoped<IAuthorizationHandler, PermissionAuthorizationHandler>();
builder.Services.AddScoped<IAuthorizationHandler, AdminRoleAuthorizationHandler>();

builder.Services.AddScoped<IAccountEmailSender, SmtpAccountEmailSender>();

builder.Services.ConfigureApplicationCookie(options =>
{
    options.LoginPath = "/Account/Login";
    options.AccessDeniedPath = "/Account/AccessDenied";
    options.ExpireTimeSpan = TimeSpan.FromMinutes(30);
    options.SlidingExpiration = true;

    options.Events.OnRedirectToLogin = context =>
    {
        if (string.Equals(
            context.Request.Headers["X-Requested-With"].ToString(),
            "XMLHttpRequest",
            StringComparison.OrdinalIgnoreCase))
        {
            context.Response.StatusCode = StatusCodes.Status401Unauthorized;
            return Task.CompletedTask;
        }

        context.Response.Redirect(context.RedirectUri);
        return Task.CompletedTask;
    };

    options.Events.OnRedirectToAccessDenied = context =>
    {
        if (string.Equals(
            context.Request.Headers["X-Requested-With"].ToString(),
            "XMLHttpRequest",
            StringComparison.OrdinalIgnoreCase))
        {
            context.Response.StatusCode = StatusCodes.Status403Forbidden;
            return Task.CompletedTask;
        }

        context.Response.Redirect(context.RedirectUri);
        return Task.CompletedTask;
    };
});

var app = builder.Build();

if (app.Configuration.GetValue<bool>($"{IdentitySeedOptions.SectionName}:Enabled"))
{
    await using var scope = app.Services.CreateAsyncScope();
    var seeder = scope.ServiceProvider.GetRequiredService<IdentitySeeder>();
    await seeder.SeedAsync();
}

// Configure the HTTP request pipeline.
if (!app.Environment.IsDevelopment())
{
    app.UseExceptionHandler("/Home/Error");
    // The default HSTS value is 30 days.
    app.UseHsts();
}

app.UseHttpsRedirection();
app.UseRouting();

app.UseAuthentication();
app.UseAuthorization();

app.MapStaticAssets().AllowAnonymous();

app.MapControllerRoute(
    name: "default",
    pattern: "{controller=Home}/{action=Index}/{id?}")
    .WithStaticAssets();

app.Run();