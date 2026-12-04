using System.Reflection;
using ClosedXML.Excel;
using DemoMVC.Controllers;
using DemoMVC.Data;
using DemoMVC.Models;
using DemoMVC.Models.Authorization;
using DemoMVC.Models.Import;
using DemoMVC.Services.Authorization;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace DemoMVC.Tests;

public sealed class ExcelImportControllerTests
{
    [Fact]
    public async Task Import_AppendsValidDepartments()
    {
        await using var database = await CreateDatabaseAsync();
        var file = CreateWorkbook(sheet =>
        {
            sheet.Cell(1, 1).Value = "DepartmentName";
            sheet.Cell(1, 2).Value = "Description";
            sheet.Cell(2, 1).Value = "Computer Science";
            sheet.Cell(2, 2).Value = "Computing";
        });

        var result = await ImportAsync(
            database.Context,
            file,
            "Departments",
            "Append");

        Assert.Equal(1, result.RowsRead);
        Assert.Equal(1, result.RowsImported);
        Assert.Empty(result.Errors);
        Assert.Equal("Computer Science",
            (await database.Context.Departments.SingleAsync(
                TestContext.Current.CancellationToken)).DepartmentName);
    }

    [Fact]
    public async Task Import_RejectsWorkbookWithMissingRequiredColumn()
    {
        await using var database = await CreateDatabaseAsync();
        var file = CreateWorkbook(sheet =>
        {
            sheet.Cell(1, 1).Value = "Description";
            sheet.Cell(2, 1).Value = "Missing department name";
        });

        var result = await ImportAsync(
            database.Context,
            file,
            "Departments",
            "Append");

        Assert.Equal(0, result.RowsImported);
        Assert.Contains(result.Errors, error => error.Contains(
            "DepartmentName",
            StringComparison.Ordinal));
        Assert.Empty(await database.Context.Departments.ToListAsync(
            TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task Import_RejectsUnreadableExcelFile()
    {
        await using var database = await CreateDatabaseAsync();
        var invalidContent = "not an xlsx file"u8.ToArray();
        var file = new FormFile(
            new MemoryStream(invalidContent),
            0,
            invalidContent.Length,
            "File",
            "invalid.xlsx");

        var result = await ImportAsync(
            database.Context,
            file,
            "Departments",
            "Append");

        Assert.Equal(0, result.RowsImported);
        Assert.NotEmpty(result.Errors);
        Assert.Empty(await database.Context.Departments.ToListAsync(
            TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task Import_RejectsStudentWithMissingRequiredData()
    {
        await using var database = await CreateDatabaseAsync();
        var file = CreateStudentWorkbook(("S001", null), includeRequiredData: false);

        var result = await ImportAsync(
            database.Context,
            file,
            "Students",
            "Append");

        Assert.Equal(1, result.RowsRead);
        Assert.Equal(0, result.RowsImported);
        Assert.Contains(result.Errors, error => error.Contains(
            "Họ tên",
            StringComparison.Ordinal));
        Assert.Empty(await database.Context.Students.ToListAsync(
            TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task Import_AppendsValidStudentWithExistingDepartment()
    {
        await using var database = await CreateDatabaseAsync();
        var department = new Department { DepartmentName = "Science" };
        database.Context.Departments.Add(department);
        await database.Context.SaveChangesAsync(TestContext.Current.CancellationToken);
        var file = CreateStudentWorkbook("S001", department.DepartmentId);

        var result = await ImportAsync(
            database.Context,
            file,
            "Students",
            "Append");

        Assert.Equal(1, result.RowsImported);
        var student = await database.Context.Students.SingleAsync(
            TestContext.Current.CancellationToken);
        Assert.Equal("S001", student.StudentCode);
        Assert.Equal(department.DepartmentId, student.DepartmentId);
    }

    [Fact]
    public async Task Import_OverwriteStudentsReplacesExistingRows()
    {
        await using var database = await CreateDatabaseAsync();
        database.Context.Students.Add(CreateStudent("OLD"));
        await database.Context.SaveChangesAsync(TestContext.Current.CancellationToken);
        var file = CreateStudentWorkbook("NEW", null);

        var result = await ImportAsync(
            database.Context,
            file,
            "Students",
            "Overwrite");

        Assert.Equal(1, result.RowsImported);
        var student = await database.Context.Students.SingleAsync(
            TestContext.Current.CancellationToken);
        Assert.Equal("NEW", student.StudentCode);
    }

    [Fact]
    public async Task Import_RejectsDuplicateStudentCodesWithoutPartialWrites()
    {
        await using var database = await CreateDatabaseAsync();
        var file = CreateStudentWorkbook(("S001", null), ("S001", null));

        var result = await ImportAsync(
            database.Context,
            file,
            "Students",
            "Append");

        Assert.Equal(0, result.RowsImported);
        Assert.Contains(result.Errors, error => error.Contains(
            "lặp",
            StringComparison.OrdinalIgnoreCase));
        Assert.Empty(await database.Context.Students.ToListAsync(
            TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task Import_RejectsStudentCodeAlreadyInDatabase()
    {
        await using var database = await CreateDatabaseAsync();
        database.Context.Students.Add(CreateStudent("S001"));
        await database.Context.SaveChangesAsync(TestContext.Current.CancellationToken);
        var file = CreateStudentWorkbook("S001", null);

        var result = await ImportAsync(
            database.Context,
            file,
            "Students",
            "Append");

        Assert.Equal(0, result.RowsImported);
        Assert.Contains(result.Errors, error => error.Contains(
            "đã tồn tại",
            StringComparison.Ordinal));
        Assert.Equal(1, await database.Context.Students.CountAsync(
            TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task Import_RejectsStudentWithUnknownDepartmentId()
    {
        await using var database = await CreateDatabaseAsync();
        var file = CreateStudentWorkbook("S001", 999);

        var result = await ImportAsync(
            database.Context,
            file,
            "Students",
            "Append");

        Assert.Equal(0, result.RowsImported);
        Assert.Contains(result.Errors, error => error.Contains(
            "DepartmentId",
            StringComparison.Ordinal));
        Assert.Empty(await database.Context.Students.ToListAsync(
            TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task Import_RejectsOverwritingDepartmentsWhenStudentsReferenceThem()
    {
        await using var database = await CreateDatabaseAsync();
        var department = new Department { DepartmentName = "Existing" };
        database.Context.Departments.Add(department);
        await database.Context.SaveChangesAsync(TestContext.Current.CancellationToken);
        database.Context.Students.Add(CreateStudent("S001", department.DepartmentId));
        await database.Context.SaveChangesAsync(TestContext.Current.CancellationToken);
        var file = CreateWorkbook(sheet =>
        {
            sheet.Cell(1, 1).Value = "DepartmentName";
            sheet.Cell(2, 1).Value = "Replacement";
        });

        var result = await ImportAsync(
            database.Context,
            file,
            "Departments",
            "Overwrite");

        Assert.Equal(0, result.RowsImported);
        Assert.Contains(result.Errors, error => error.Contains(
            "sinh viên",
            StringComparison.OrdinalIgnoreCase));
        Assert.Equal("Existing",
            (await database.Context.Departments.SingleAsync(
                TestContext.Current.CancellationToken)).DepartmentName);
    }

    [Fact]
    public async Task Import_OverwritesDepartmentsWhenNoStudentsReferenceThem()
    {
        await using var database = await CreateDatabaseAsync();
        database.Context.Departments.Add(
            new Department { DepartmentName = "Existing" });
        await database.Context.SaveChangesAsync(TestContext.Current.CancellationToken);
        var file = CreateWorkbook(sheet =>
        {
            sheet.Cell(1, 1).Value = "DepartmentName";
            sheet.Cell(2, 1).Value = "Replacement";
        });

        var result = await ImportAsync(
            database.Context,
            file,
            "Departments",
            "Overwrite");

        Assert.Equal(1, result.RowsImported);
        Assert.Equal("Replacement",
            (await database.Context.Departments.SingleAsync(
                TestContext.Current.CancellationToken)).DepartmentName);
    }

    [Theory]
    [InlineData("AspNetUsers")]
    [InlineData("AspNetRoles")]
    [InlineData("AspNetUserRoles")]
    public async Task Import_RejectsIdentityTables(string tableName)
    {
        await using var database = await CreateDatabaseAsync();
        var file = CreateWorkbook(sheet =>
        {
            sheet.Cell(1, 1).Value = "DepartmentName";
            sheet.Cell(2, 1).Value = "Should not be imported";
        });

        var result = await ImportAsync(
            database.Context,
            file,
            tableName,
            "Append");

        Assert.Equal(0, result.RowsImported);
        Assert.NotEmpty(result.Errors);
        Assert.Empty(await database.Context.Departments.ToListAsync(
            TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task Import_RequiresExplicitConfirmation()
    {
        await using var database = await CreateDatabaseAsync();
        var file = CreateWorkbook(sheet =>
        {
            sheet.Cell(1, 1).Value = "DepartmentName";
            sheet.Cell(2, 1).Value = "Not confirmed";
        });

        var result = await ImportAsync(
            database.Context,
            file,
            "Departments",
            "Append",
            confirmed: false);

        Assert.Equal(0, result.RowsImported);
        Assert.NotEmpty(result.Errors);
        Assert.Empty(await database.Context.Departments.ToListAsync(
            TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task Import_AppendsValidPermissions()
    {
        await using var database = await CreateDatabaseAsync();
        var file = CreatePermissionWorkbook(
            ("Student.Index", "View students", "View student list"));

        var result = await ImportAsync(
            database.Context,
            file,
            "Permissions",
            "Append");

        Assert.Equal(1, result.RowsImported);
        Assert.Equal("Student.Index",
            (await database.Context.Permissions.SingleAsync(
                TestContext.Current.CancellationToken)).Key);
    }

    [Fact]
    public async Task Import_OverwritesUnreferencedPermissions()
    {
        await using var database = await CreateDatabaseAsync();
        await SeedPermissionAsync(database, "Old.Permission");
        var file = CreatePermissionWorkbook(
            ("New.Permission", "New permission", "Imported permission"));

        var result = await ImportAsync(
            database.Context,
            file,
            "Permissions",
            "Overwrite");

        Assert.Equal(1, result.RowsImported);
        var permission = await database.Context.Permissions.SingleAsync(
            TestContext.Current.CancellationToken);
        Assert.Equal("New.Permission", permission.Key);
    }

    [Fact]
    public async Task Import_OverwritesPermissionsWithoutBreakingExistingLinks()
    {
        await using var database = await CreateDatabaseAsync();
        await SeedRoleAsync(database, "admin-role", "Admin");
        await SeedPermissionAsync(database, "Student.Index");
        await SeedRolePermissionAsync(database, "admin-role", "Student.Index");
        var file = CreatePermissionWorkbook(
            ("Student.Index", "Updated name", "Updated description"),
            ("Student.Details", "View details", "View student details"));

        var result = await ImportAsync(
            database.Context,
            file,
            "Permissions",
            "Overwrite");

        Assert.Equal(2, result.RowsImported);
        var updated = await database.Context.Permissions.SingleAsync(
            permission => permission.Key == "Student.Index",
            TestContext.Current.CancellationToken);
        Assert.Equal("Updated name", updated.Name);
        Assert.Equal(1, await database.Context.RolePermissions.CountAsync(
            TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task Import_RejectsDuplicatePermissionKeys()
    {
        await using var database = await CreateDatabaseAsync();
        var file = CreatePermissionWorkbook(
            ("Student.Index", "First", "First permission"),
            ("Student.Index", "Duplicate", "Duplicate permission"));

        var result = await ImportAsync(
            database.Context,
            file,
            "Permissions",
            "Append");

        Assert.Equal(0, result.RowsImported);
        Assert.Contains(result.Errors, error => error.Contains(
            "Key bị lặp",
            StringComparison.Ordinal));
        Assert.Empty(await database.Context.Permissions.ToListAsync(
            TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task Import_RefusesPermissionOverwriteThatWouldDeleteAssignedKey()
    {
        await using var database = await CreateDatabaseAsync();
        await SeedRoleAsync(database, "admin-role", "Admin");
        await SeedPermissionAsync(database, "Student.Index");
        await SeedRolePermissionAsync(database, "admin-role", "Student.Index");
        var file = CreatePermissionWorkbook(
            ("Student.Details", "View details", "View student details"));

        var result = await ImportAsync(
            database.Context,
            file,
            "Permissions",
            "Overwrite");

        Assert.Equal(0, result.RowsImported);
        Assert.Contains(result.Errors, error => error.Contains(
            "đang được RolePermissions tham chiếu",
            StringComparison.Ordinal));
        Assert.Equal("Student.Index",
            (await database.Context.Permissions.SingleAsync(
                TestContext.Current.CancellationToken)).Key);
        Assert.Equal(1, await database.Context.RolePermissions.CountAsync(
            TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task Import_AppendsValidRolePermission()
    {
        await using var database = await CreateDatabaseAsync();
        await SeedRoleAsync(database, "manager-role", "Manager");
        await SeedPermissionAsync(database, "Student.Index");
        var file = CreateRolePermissionsWorkbook(
            ("manager-role", "Student.Index"));

        var result = await ImportAsync(
            database.Context,
            file,
            "RolePermissions",
            "Append");

        Assert.Equal(1, result.RowsImported);
        Assert.Equal(1, await database.Context.RolePermissions.CountAsync(
            TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task Import_OverwritesRolePermissionsAndKeepsAdminAssignments()
    {
        await using var database = await CreateDatabaseAsync();
        await SeedRoleAsync(database, "admin-role", "Admin");
        await SeedRoleAsync(database, "manager-role", "Manager");
        await SeedPermissionAsync(database, "Student.Index");
        await SeedPermissionAsync(database, "Student.Edit");
        await SeedRolePermissionAsync(database, "admin-role", "Student.Index");
        await SeedRolePermissionAsync(database, "manager-role", "Student.Index");
        var file = CreateRolePermissionsWorkbook(
            ("admin-role", "Student.Index"),
            ("manager-role", "Student.Edit"));

        var result = await ImportAsync(
            database.Context,
            file,
            "RolePermissions",
            "Overwrite");

        Assert.Equal(2, result.RowsImported);
        var imported = await database.Context.RolePermissions
            .OrderBy(item => item.RoleId)
            .ThenBy(item => item.PermissionKey)
            .ToListAsync(TestContext.Current.CancellationToken);
        Assert.Contains(imported, item =>
            item.RoleId == "admin-role" && item.PermissionKey == "Student.Index");
        Assert.Contains(imported, item =>
            item.RoleId == "manager-role" && item.PermissionKey == "Student.Edit");
        Assert.DoesNotContain(imported, item =>
            item.RoleId == "manager-role" && item.PermissionKey == "Student.Index");
    }

    [Fact]
    public async Task Import_RejectsRolePermissionWithUnknownRoleId()
    {
        await using var database = await CreateDatabaseAsync();
        await SeedPermissionAsync(database, "Student.Index");
        var file = CreateRolePermissionsWorkbook(
            ("missing-role", "Student.Index"));

        var result = await ImportAsync(
            database.Context,
            file,
            "RolePermissions",
            "Append");

        Assert.Equal(0, result.RowsImported);
        Assert.Contains(result.Errors, error => error.Contains(
            "RoleId",
            StringComparison.Ordinal));
        Assert.Empty(await database.Context.RolePermissions.ToListAsync(
            TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task Import_RejectsRolePermissionWithUnknownPermissionKey()
    {
        await using var database = await CreateDatabaseAsync();
        await SeedRoleAsync(database, "manager-role", "Manager");
        var file = CreateRolePermissionsWorkbook(
            ("manager-role", "Missing.Permission"));

        var result = await ImportAsync(
            database.Context,
            file,
            "RolePermissions",
            "Append");

        Assert.Equal(0, result.RowsImported);
        Assert.Contains(result.Errors, error => error.Contains(
            "PermissionKey",
            StringComparison.Ordinal));
        Assert.Empty(await database.Context.RolePermissions.ToListAsync(
            TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task Import_RejectsDuplicateRolePermissionPairs()
    {
        await using var database = await CreateDatabaseAsync();
        await SeedRoleAsync(database, "manager-role", "Manager");
        await SeedPermissionAsync(database, "Student.Index");
        var file = CreateRolePermissionsWorkbook(
            ("manager-role", "Student.Index"),
            ("manager-role", "Student.Index"));

        var result = await ImportAsync(
            database.Context,
            file,
            "RolePermissions",
            "Append");

        Assert.Equal(0, result.RowsImported);
        Assert.Contains(result.Errors, error => error.Contains(
            "bị lặp",
            StringComparison.Ordinal));
        Assert.Empty(await database.Context.RolePermissions.ToListAsync(
            TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task Import_RejectsRolePermissionPairAlreadyInDatabase()
    {
        await using var database = await CreateDatabaseAsync();
        await SeedRoleAsync(database, "manager-role", "Manager");
        await SeedPermissionAsync(database, "Student.Index");
        await SeedRolePermissionAsync(database, "manager-role", "Student.Index");
        var file = CreateRolePermissionsWorkbook(
            ("manager-role", "Student.Index"));

        var result = await ImportAsync(
            database.Context,
            file,
            "RolePermissions",
            "Append");

        Assert.Equal(0, result.RowsImported);
        Assert.Contains(result.Errors, error => error.Contains(
            "đã tồn tại",
            StringComparison.Ordinal));
        Assert.Equal(1, await database.Context.RolePermissions.CountAsync(
            TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task Import_RefusesOverwriteThatWouldRemoveExistingAdminGrant()
    {
        await using var database = await CreateDatabaseAsync();
        await SeedRoleAsync(database, "admin-role", "Admin");
        await SeedRoleAsync(database, "manager-role", "Manager");
        await SeedPermissionAsync(database, "Student.Index");
        await SeedPermissionAsync(database, "Student.Edit");
        await SeedRolePermissionAsync(database, "admin-role", "Student.Index");
        var file = CreateRolePermissionsWorkbook(
            ("manager-role", "Student.Edit"));

        var result = await ImportAsync(
            database.Context,
            file,
            "RolePermissions",
            "Overwrite");

        Assert.Equal(0, result.RowsImported);
        Assert.Contains(result.Errors, error => error.Contains(
            "liên kết quyền đang có của Admin",
            StringComparison.Ordinal));
        Assert.Single(await database.Context.RolePermissions.ToListAsync(
            TestContext.Current.CancellationToken));
    }

    [Fact]
    public void Controller_UsesExistingAdminPolicy()
    {
        var authorize = typeof(ExcelImportController)
            .GetCustomAttribute<AuthorizeAttribute>();

        Assert.Equal(PermissionPolicyProvider.AdminPolicy, authorize?.Policy);
    }

    private static async Task<ExcelImportResultViewModel> ImportAsync(
        ApplicationDbContext context,
        IFormFile file,
        string tableName,
        string mode,
        bool confirmed = true)
    {
        context.ChangeTracker.Clear();
        var controller = new ExcelImportController(
            context,
            NullLogger<ExcelImportController>.Instance);
        var action = await controller.Import(
            new ExcelImportViewModel
            {
                File = file,
                TableName = tableName,
                Mode = mode,
                Confirmed = confirmed
            },
            TestContext.Current.CancellationToken);

        var view = Assert.IsType<ViewResult>(action);
        return Assert.IsType<ExcelImportViewModel>(view.Model).Result;
    }

    private static FormFile CreateStudentWorkbook(
        string studentCode,
        int? departmentId,
        bool includeRequiredData = true) =>
        CreateStudentWorkbook((studentCode, departmentId), includeRequiredData);

    private static FormFile CreateStudentWorkbook(
        (string StudentCode, int? DepartmentId) student,
        bool includeRequiredData = true) =>
        CreateStudentWorkbook([student], includeRequiredData);

    private static FormFile CreateStudentWorkbook(
        params (string StudentCode, int? DepartmentId)[] students) =>
        CreateStudentWorkbook(students, includeRequiredData: true);

    private static FormFile CreateStudentWorkbook(
        (string StudentCode, int? DepartmentId)[] students,
        bool includeRequiredData = true) =>
        CreateWorkbook(sheet =>
        {
            string[] headers =
            [
                "StudentCode", "Fullname", "Address", "Email",
                "Age", "GPA", "University", "DepartmentId"
            ];
            for (var column = 0; column < headers.Length; column++)
            {
                sheet.Cell(1, column + 1).Value = headers[column];
            }

            for (var index = 0; index < students.Length; index++)
            {
                var row = index + 2;
                sheet.Cell(row, 1).Value = students[index].StudentCode;
                sheet.Cell(row, 2).Value = includeRequiredData
                    ? $"Student {index + 1}"
                    : string.Empty;
                sheet.Cell(row, 3).Value = "Address";
                sheet.Cell(row, 4).Value = $"s{index + 1}@example.test";
                sheet.Cell(row, 5).Value = 20;
                sheet.Cell(row, 6).Value = 3.5;
                sheet.Cell(row, 7).Value = "University";
                if (students[index].DepartmentId is int departmentId)
                {
                    sheet.Cell(row, 8).Value = departmentId;
                }
            }
        });

    private static FormFile CreatePermissionWorkbook(
        params (string Key, string Name, string Description)[] permissions) =>
        CreateWorkbook(sheet =>
        {
            sheet.Cell(1, 1).Value = "Key";
            sheet.Cell(1, 2).Value = "Name";
            sheet.Cell(1, 3).Value = "Description";
            for (var index = 0; index < permissions.Length; index++)
            {
                var row = index + 2;
                sheet.Cell(row, 1).Value = permissions[index].Key;
                sheet.Cell(row, 2).Value = permissions[index].Name;
                sheet.Cell(row, 3).Value = permissions[index].Description;
            }
        });

    private static FormFile CreateRolePermissionsWorkbook(
        params (string RoleId, string PermissionKey)[] assignments) =>
        CreateWorkbook(sheet =>
        {
            sheet.Cell(1, 1).Value = "RoleId";
            sheet.Cell(1, 2).Value = "PermissionKey";
            for (var index = 0; index < assignments.Length; index++)
            {
                var row = index + 2;
                sheet.Cell(row, 1).Value = assignments[index].RoleId;
                sheet.Cell(row, 2).Value = assignments[index].PermissionKey;
            }
        });

    private static FormFile CreateWorkbook(Action<IXLWorksheet> populate)
    {
        using var workbook = new XLWorkbook();
        var worksheet = workbook.AddWorksheet("Import");
        populate(worksheet);
        using var stream = new MemoryStream();
        workbook.SaveAs(stream);
        var content = stream.ToArray();
        return new FormFile(
            new MemoryStream(content),
            0,
            content.Length,
            "File",
            "import.xlsx");
    }

    private static Student CreateStudent(string studentCode, int? departmentId = null) =>
        new()
        {
            StudentCode = studentCode,
            Fullname = "Existing Student",
            Address = "Address",
            Email = $"{studentCode}@example.test",
            Age = 20,
            GPA = 3.5,
            University = "University",
            DepartmentId = departmentId
        };

    private static async Task SeedRoleAsync(
        TestDatabase database,
        string roleId,
        string roleName)
    {
        await database.Context.Database.ExecuteSqlRawAsync(
            "INSERT INTO AspNetRoles (Id, NormalizedName) VALUES ({0}, {1});",
            [roleId, roleName.ToUpperInvariant()],
            TestContext.Current.CancellationToken);
    }

    private static async Task SeedPermissionAsync(
        TestDatabase database,
        string key)
    {
        database.Context.Permissions.Add(new Permission
        {
            Key = key,
            Name = key,
            Description = $"Description for {key}"
        });
        await database.Context.SaveChangesAsync(TestContext.Current.CancellationToken);
    }

    private static async Task SeedRolePermissionAsync(
        TestDatabase database,
        string roleId,
        string permissionKey)
    {
        database.Context.RolePermissions.Add(new RolePermission
        {
            RoleId = roleId,
            PermissionKey = permissionKey
        });
        await database.Context.SaveChangesAsync(TestContext.Current.CancellationToken);
    }

    private static async Task<TestDatabase> CreateDatabaseAsync()
    {
        var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync(TestContext.Current.CancellationToken);
        var options = new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseSqlite(connection)
            .Options;
        var context = new ApplicationDbContext(options);
        await context.Database.ExecuteSqlRawAsync(
            """
            CREATE TABLE Departments (
                DepartmentId INTEGER NOT NULL CONSTRAINT PK_Departments PRIMARY KEY AUTOINCREMENT,
                DepartmentName TEXT NOT NULL,
                Description TEXT NULL
            );
            """,
            TestContext.Current.CancellationToken);
        await context.Database.ExecuteSqlRawAsync(
            """
            CREATE TABLE Students (
                Id INTEGER NOT NULL CONSTRAINT PK_Students PRIMARY KEY AUTOINCREMENT,
                StudentCode TEXT NOT NULL,
                Fullname TEXT NOT NULL,
                Address TEXT NOT NULL,
                Email TEXT NOT NULL,
                Age INTEGER NOT NULL,
                GPA REAL NOT NULL,
                University TEXT NOT NULL,
                DepartmentId INTEGER NULL,
                CONSTRAINT FK_Students_Departments_DepartmentId
                    FOREIGN KEY (DepartmentId)
                    REFERENCES Departments (DepartmentId)
                    ON DELETE RESTRICT
            );
            """,
            TestContext.Current.CancellationToken);
        await context.Database.ExecuteSqlRawAsync(
            "CREATE UNIQUE INDEX IX_Students_StudentCode ON Students (StudentCode);",
            TestContext.Current.CancellationToken);
        await context.Database.ExecuteSqlRawAsync(
            "CREATE INDEX IX_Students_DepartmentId ON Students (DepartmentId);",
            TestContext.Current.CancellationToken);
        await context.Database.ExecuteSqlRawAsync(
            """
            CREATE TABLE AspNetRoles (
                Id TEXT NOT NULL CONSTRAINT PK_AspNetRoles PRIMARY KEY,
                NormalizedName TEXT NULL
            );
            """,
            TestContext.Current.CancellationToken);
        await context.Database.ExecuteSqlRawAsync(
            """
            CREATE TABLE Permissions (
                Key TEXT NOT NULL CONSTRAINT PK_Permissions PRIMARY KEY,
                Name TEXT NOT NULL,
                Description TEXT NOT NULL
            );
            """,
            TestContext.Current.CancellationToken);
        await context.Database.ExecuteSqlRawAsync(
            """
            CREATE TABLE RolePermissions (
                RoleId TEXT NOT NULL,
                PermissionKey TEXT NOT NULL,
                CONSTRAINT PK_RolePermissions PRIMARY KEY (RoleId, PermissionKey),
                CONSTRAINT FK_RolePermissions_AspNetRoles_RoleId
                    FOREIGN KEY (RoleId) REFERENCES AspNetRoles (Id) ON DELETE CASCADE,
                CONSTRAINT FK_RolePermissions_Permissions_PermissionKey
                    FOREIGN KEY (PermissionKey) REFERENCES Permissions (Key) ON DELETE CASCADE
            );
            """,
            TestContext.Current.CancellationToken);
        return new TestDatabase(connection, context);
    }

    private sealed class TestDatabase(
        SqliteConnection connection,
        ApplicationDbContext context) : IAsyncDisposable
    {
        public ApplicationDbContext Context { get; } = context;

        public async ValueTask DisposeAsync()
        {
            await Context.DisposeAsync();
            await connection.DisposeAsync();
        }
    }
}
