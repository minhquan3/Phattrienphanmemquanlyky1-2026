namespace DemoMVC.Models.Administration;

public sealed class UserSummaryViewModel
{
    public required string Id { get; init; }
    public required string Email { get; init; }
    public required IReadOnlyList<string> Roles { get; init; }
}

public sealed class UserListViewModel
{
    public string SearchTerm { get; set; } = string.Empty;
    public IReadOnlyList<UserSummaryViewModel> Users { get; set; } =
        Array.Empty<UserSummaryViewModel>();
}

public sealed class UserRoleAssignmentViewModel
{
    public required string UserId { get; init; }
    public required string Email { get; init; }
    public List<string> SelectedRoleIds { get; set; } = [];
    public IReadOnlyList<RoleOptionViewModel> AvailableRoles { get; init; } =
        Array.Empty<RoleOptionViewModel>();
}

public sealed class RoleOptionViewModel
{
    public required string Id { get; init; }
    public required string Name { get; init; }
    public bool Selected { get; init; }
}
