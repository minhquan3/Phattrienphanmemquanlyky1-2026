namespace DemoMVC.Services.Authorization;

public sealed record PermissionDefinition(string Key, string Name, string Description);

public static class PermissionCatalog
{
    public static IReadOnlyList<PermissionDefinition> All { get; } =
    [
        new("Student.Index", "Xem danh sách sinh viên", "Truy cập danh sách sinh viên."),
        new("Student.Details", "Xem chi tiết sinh viên", "Xem thông tin chi tiết sinh viên."),
        new("Student.Create", "Thêm sinh viên", "Mở và xử lý thao tác tạo sinh viên."),
        new("Student.Edit", "Sửa sinh viên", "Mở và xử lý thao tác sửa sinh viên."),
        new("Student.Delete", "Xóa sinh viên", "Mở và xử lý thao tác xóa sinh viên."),
        new("Departments.Index", "Xem danh sách khoa", "Truy cập danh sách khoa."),
        new("Departments.Details", "Xem chi tiết khoa", "Xem thông tin chi tiết khoa."),
        new("Departments.Create", "Thêm khoa", "Mở và xử lý thao tác tạo khoa."),
        new("Departments.Edit", "Sửa khoa", "Mở và xử lý thao tác sửa khoa."),
        new("Departments.Delete", "Xóa khoa", "Mở và xử lý thao tác xóa khoa.")
    ];
}
