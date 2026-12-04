using System.ComponentModel.DataAnnotations;
using DemoMVC.Configuration;
using DemoMVC.Models;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace DemoMVC.Data;

public sealed class IdentitySeeder
{
    private static readonly string[] RoleNames = ["Admin", "Manager", "User"];

    private readonly ApplicationDbContext _dbContext;
    private readonly RoleManager<IdentityRole> _roleManager;
    private readonly UserManager<ApplicationUser> _userManager;
    private readonly IdentitySeedOptions _options;
    private readonly ILogger<IdentitySeeder> _logger;

    public IdentitySeeder(
        ApplicationDbContext dbContext,
        RoleManager<IdentityRole> roleManager,
        UserManager<ApplicationUser> userManager,
        IOptions<IdentitySeedOptions> options,
        ILogger<IdentitySeeder> logger)
    {
        _dbContext = dbContext;
        _roleManager = roleManager;
        _userManager = userManager;
        _options = options.Value;
        _logger = logger;
    }

    public async Task SeedAsync()
    {
        if (!_options.Enabled)
        {
            return;
        }

        var actualDatabase = _dbContext.Database.GetDbConnection().Database;
        if (string.IsNullOrWhiteSpace(_options.ExpectedDatabase) ||
            !string.Equals(
                actualDatabase,
                _options.ExpectedDatabase,
                StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException(
                $"Identity seeding stopped: expected database '{_options.ExpectedDatabase}', " +
                $"but the configured connection targets '{actualDatabase}'.");
        }

        await EnsureRolesAsync();

        if (string.IsNullOrWhiteSpace(_options.AdminEmail) ||
            string.IsNullOrWhiteSpace(_options.AdminPassword))
        {
            _logger.LogWarning(
                "Identity roles are ready, but no Admin account was created because Admin seed credentials are missing.");
            return;
        }

        var email = _options.AdminEmail.Trim();
        if (!new EmailAddressAttribute().IsValid(email))
        {
            throw new InvalidOperationException(
                "Identity seeding stopped because IdentitySeed:AdminEmail is not a valid email address.");
        }

        var admin = await _userManager.FindByEmailAsync(email);
        if (admin is null)
        {
            var candidate = new ApplicationUser
            {
                UserName = email,
                Email = email,
                EmailConfirmed = false
            };

            var createResult = await _userManager.CreateAsync(candidate, _options.AdminPassword);
            if (createResult.Succeeded)
            {
                admin = candidate;
            }
            else
            {
                admin = await _userManager.FindByEmailAsync(email);
                if (admin is null)
                {
                    throw new InvalidOperationException(
                        $"Could not create the configured Admin account. Identity errors: {FormatErrorCodes(createResult)}");
                }
            }
        }

        await EnsureAdminRoleAsync(admin);
    }

    private async Task EnsureRolesAsync()
    {
        foreach (var roleName in RoleNames)
        {
            if (await _roleManager.RoleExistsAsync(roleName))
            {
                continue;
            }

            var result = await _roleManager.CreateAsync(new IdentityRole(roleName));
            if (!result.Succeeded && !await _roleManager.RoleExistsAsync(roleName))
            {
                throw new InvalidOperationException(
                    $"Could not create Identity role '{roleName}'. Identity errors: {FormatErrorCodes(result)}");
            }
        }
    }

    private async Task EnsureAdminRoleAsync(ApplicationUser admin)
    {
        if ((await _userManager.GetRolesAsync(admin)).Contains("Admin", StringComparer.Ordinal))
        {
            return;
        }

        var result = await _userManager.AddToRoleAsync(admin, "Admin");
        if (!result.Succeeded &&
            !(await _userManager.GetRolesAsync(admin)).Contains("Admin", StringComparer.Ordinal))
        {
            throw new InvalidOperationException(
                $"Could not assign the Admin role to the configured account. Identity errors: {FormatErrorCodes(result)}");
        }
    }

    private static string FormatErrorCodes(IdentityResult result)
    {
        return string.Join(", ", result.Errors.Select(error => error.Code));
    }
}
