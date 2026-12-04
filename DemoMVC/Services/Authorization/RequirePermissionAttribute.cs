using Microsoft.AspNetCore.Authorization;

namespace DemoMVC.Services.Authorization;

[AttributeUsage(AttributeTargets.Method, AllowMultiple = false, Inherited = true)]
public sealed class RequirePermissionAttribute : AuthorizeAttribute
{
    public RequirePermissionAttribute(string permissionKey)
    {
        Policy = PermissionPolicyProvider.PermissionPolicyPrefix + permissionKey;
    }
}
