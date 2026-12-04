namespace DemoMVC.Models.Authorization;

public sealed class Permission
{
    public string Key { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string Description { get; set; } = string.Empty;

    public ICollection<RolePermission> RolePermissions { get; set; } =
        new List<RolePermission>();
}
