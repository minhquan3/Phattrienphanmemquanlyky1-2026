using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace DemoMVC.Migrations
{
    /// <inheritdoc />
    public partial class DynamicRolePermissions : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "Permissions",
                columns: table => new
                {
                    Key = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: false),
                    Name = table.Column<string>(type: "nvarchar(150)", maxLength: 150, nullable: false),
                    Description = table.Column<string>(type: "nvarchar(400)", maxLength: 400, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Permissions", x => x.Key);
                });

            migrationBuilder.CreateTable(
                name: "RolePermissions",
                columns: table => new
                {
                    RoleId = table.Column<string>(type: "nvarchar(450)", nullable: false),
                    PermissionKey = table.Column<string>(type: "nvarchar(128)", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_RolePermissions", x => new { x.RoleId, x.PermissionKey });
                    table.ForeignKey(
                        name: "FK_RolePermissions_AspNetRoles_RoleId",
                        column: x => x.RoleId,
                        principalTable: "AspNetRoles",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_RolePermissions_Permissions_PermissionKey",
                        column: x => x.PermissionKey,
                        principalTable: "Permissions",
                        principalColumn: "Key",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_RolePermissions_PermissionKey",
                table: "RolePermissions",
                column: "PermissionKey");

            migrationBuilder.InsertData(
                table: "Permissions",
                columns: new[] { "Key", "Name", "Description" },
                values: new object[,]
                {
                    { "Student.Index", "Xem danh sách sinh viên", "Truy cập danh sách sinh viên." },
                    { "Student.Details", "Xem chi tiết sinh viên", "Xem thông tin chi tiết sinh viên." },
                    { "Student.Create", "Thêm sinh viên", "Mở và xử lý thao tác tạo sinh viên." },
                    { "Student.Edit", "Sửa sinh viên", "Mở và xử lý thao tác sửa sinh viên." },
                    { "Student.Delete", "Xóa sinh viên", "Mở và xử lý thao tác xóa sinh viên." },
                    { "Departments.Index", "Xem danh sách khoa", "Truy cập danh sách khoa." },
                    { "Departments.Details", "Xem chi tiết khoa", "Xem thông tin chi tiết khoa." },
                    { "Departments.Create", "Thêm khoa", "Mở và xử lý thao tác tạo khoa." },
                    { "Departments.Edit", "Sửa khoa", "Mở và xử lý thao tác sửa khoa." },
                    { "Departments.Delete", "Xóa khoa", "Mở và xử lý thao tác xóa khoa." }
                });

            migrationBuilder.Sql(
                """
                INSERT INTO [RolePermissions] ([RoleId], [PermissionKey])
                SELECT [r].[Id], [p].[Key]
                FROM [AspNetRoles] AS [r]
                CROSS JOIN [Permissions] AS [p]
                WHERE [r].[NormalizedName] IN (N'ADMIN', N'MANAGER');

                INSERT INTO [RolePermissions] ([RoleId], [PermissionKey])
                SELECT [r].[Id], [p].[Key]
                FROM [AspNetRoles] AS [r]
                CROSS JOIN [Permissions] AS [p]
                WHERE [r].[NormalizedName] = N'USER'
                  AND [p].[Key] IN (
                    N'Student.Index',
                    N'Student.Details',
                    N'Departments.Index',
                    N'Departments.Details'
                  );
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "RolePermissions");

            migrationBuilder.DropTable(
                name: "Permissions");
        }
    }
}
