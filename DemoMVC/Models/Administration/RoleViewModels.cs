using System.ComponentModel.DataAnnotations;

namespace DemoMVC.Models.Administration;

public sealed class RoleSummaryViewModel
{
    public required string Id { get; init; }
    public required string Name { get; init; }
    public int UserCount { get; init; }
}

public sealed class RoleFormViewModel
{
    public string? Id { get; set; }

    [Required(ErrorMessage = "Vui lòng nhập tên Role.")]
    [StringLength(256, ErrorMessage = "Tên Role không được vượt quá 256 ký tự.")]
    public string Name { get; set; } = string.Empty;
}
