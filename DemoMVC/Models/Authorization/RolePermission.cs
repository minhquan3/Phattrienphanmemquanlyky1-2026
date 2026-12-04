using Microsoft.AspNetCore.Identity;

namespace DemoMVC.Models.Authorization;

public sealed class RolePermission
{
    public string RoleId { get; set; } = string.Empty;
    public string PermissionKey { get; set; } = string.Empty;

    public IdentityRole? Role { get; set; }
    public Permission? Permission { get; set; }
}
