using System.Security.Claims;
using DemoMVC.Data;
using Microsoft.AspNetCore.Authorization;
using Microsoft.EntityFrameworkCore;

namespace DemoMVC.Services.Authorization;

public sealed class PermissionAuthorizationHandler
    : AuthorizationHandler<PermissionRequirement>
{
    private readonly ApplicationDbContext _dbContext;

    public PermissionAuthorizationHandler(ApplicationDbContext dbContext)
    {
        _dbContext = dbContext;
    }

    protected override async Task HandleRequirementAsync(
        AuthorizationHandlerContext context,
        PermissionRequirement requirement)
    {
        var userId = context.User.FindFirstValue(ClaimTypes.NameIdentifier);
        if (string.IsNullOrWhiteSpace(userId) ||
            string.IsNullOrWhiteSpace(requirement.PermissionKey))
        {
            return;
        }

        var hasPermission = await _dbContext.RolePermissions.AnyAsync(rolePermission =>
            rolePermission.PermissionKey == requirement.PermissionKey &&
            _dbContext.UserRoles.Any(userRole =>
                userRole.UserId == userId &&
                userRole.RoleId == rolePermission.RoleId));

        if (hasPermission)
        {
            context.Succeed(requirement);
        }
    }
}

public sealed class AdminRoleAuthorizationHandler
    : AuthorizationHandler<AdminRoleRequirement>
{
    private readonly ApplicationDbContext _dbContext;

    public AdminRoleAuthorizationHandler(ApplicationDbContext dbContext)
    {
        _dbContext = dbContext;
    }

    protected override async Task HandleRequirementAsync(
        AuthorizationHandlerContext context,
        AdminRoleRequirement requirement)
    {
        var userId = context.User.FindFirstValue(ClaimTypes.NameIdentifier);
        if (string.IsNullOrWhiteSpace(userId))
        {
            return;
        }

        var isAdmin = await _dbContext.UserRoles.AnyAsync(userRole =>
            userRole.UserId == userId &&
            _dbContext.Roles.Any(role =>
                role.Id == userRole.RoleId &&
                role.NormalizedName == "ADMIN"));

        if (isAdmin)
        {
            context.Succeed(requirement);
        }
    }
}
