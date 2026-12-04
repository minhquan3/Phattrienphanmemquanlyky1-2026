namespace DemoMVC.Models.Administration;

public sealed class RolePermissionSummaryViewModel
{
    public required string RoleId { get; init; }
    public required string RoleName { get; init; }
}

public sealed class PermissionOptionViewModel
{
    public required string Key { get; init; }
    public required string Name { get; init; }
    public required string Description { get; init; }
    public bool Selected { get; init; }
}

public sealed class RolePermissionAssignmentViewModel
{
    public required string RoleId { get; init; }
    public required string RoleName { get; init; }
    public List<string> SelectedPermissionKeys { get; set; } = [];
    public IReadOnlyList<PermissionOptionViewModel> Permissions { get; init; } =
        Array.Empty<PermissionOptionViewModel>();
}
