using System.Data.Common;
using System.ComponentModel.DataAnnotations;
using System.Globalization;
using System.Xml;
using ClosedXML.Excel;
using DemoMVC.Data;
using DemoMVC.Models;
using DemoMVC.Models.Authorization;
using DemoMVC.Models.Import;
using DemoMVC.Services.Authorization;
using DocumentFormat.OpenXml.Packaging;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace DemoMVC.Controllers;

[Authorize(Policy = PermissionPolicyProvider.AdminPolicy)]
public sealed class ExcelImportController : Controller
{
    private const long MaxFileSize = 10 * 1024 * 1024;
    private const int MaxDataRows = 5000;
    private const int MaxColumns = 20;
    private const int MaxDisplayedErrors = 100;
    private static readonly string[] DepartmentHeaders = ["DepartmentName", "Description"];
    private static readonly string[] StudentHeaders =
    [
        "StudentCode", "Fullname", "Address", "Email",
        "Age", "GPA", "University", "DepartmentId"
    ];
    private static readonly string[] PermissionHeaders = ["Key", "Name", "Description"];
    private static readonly string[] RolePermissionHeaders = ["RoleId", "PermissionKey"];

    private readonly ApplicationDbContext _context;
    private readonly ILogger<ExcelImportController> _logger;

    public ExcelImportController(
        ApplicationDbContext context,
        ILogger<ExcelImportController> logger)
    {
        _context = context;
        _logger = logger;
    }

    [HttpGet]
    public IActionResult Index() => View(new ExcelImportViewModel());

    [HttpPost]
    [ValidateAntiForgeryToken]
    [RequestSizeLimit(12 * 1024 * 1024)]
    [RequestFormLimits(MultipartBodyLengthLimit = 12 * 1024 * 1024)]
    public async Task<IActionResult> Import(
        ExcelImportViewModel model,
        CancellationToken cancellationToken)
    {
        model.Result = new ExcelImportResultViewModel();
        if (model.TableName is not (
                "Departments" or "Students" or "Permissions" or "RolePermissions"))
        {
            AddError(
                model.Result,
                "Chỉ hỗ trợ nhập Departments, Students, Permissions hoặc RolePermissions.");
        }

        if (model.Mode is not ("Append" or "Overwrite"))
        {
            AddError(model.Result, "Chế độ nhập không hợp lệ.");
        }

        if (!model.Confirmed)
        {
            AddError(model.Result, "Hãy xác nhận thao tác nhập dữ liệu trước khi tiếp tục.");
        }

        if (model.File is null || model.File.Length == 0)
        {
            AddError(model.Result, "Vui lòng chọn file Excel .xlsx có dữ liệu.");
        }
        else
        {
            if (!string.Equals(
                    Path.GetExtension(model.File.FileName),
                    ".xlsx",
                    StringComparison.OrdinalIgnoreCase))
            {
                AddError(model.Result, "Chỉ chấp nhận file có định dạng .xlsx.");
            }

            if (model.File.Length > MaxFileSize)
            {
                AddError(model.Result, "Kích thước file không được vượt quá 10 MB.");
            }
        }

        if (model.Result.Errors.Count > 0)
        {
            return View("Index", model);
        }

        List<ImportRow<Department>> departments = [];
        List<ImportRow<Student>> students = [];
        List<ImportRow<Permission>> permissions = [];
        List<ImportRow<RolePermission>> rolePermissions = [];
        try
        {
            await using var stream = model.File!.OpenReadStream();
            using var workbook = new XLWorkbook(stream);
            if (workbook.Worksheets.Count != 1)
            {
                AddError(model.Result, "File phải có đúng một worksheet dữ liệu.");
            }
            else
            {
                var worksheet = workbook.Worksheet(1);
                switch (model.TableName)
                {
                    case "Departments":
                        departments = ReadDepartments(worksheet, model.Result);
                        break;
                    case "Students":
                        students = ReadStudents(worksheet, model.Result);
                        break;
                    case "Permissions":
                        permissions = ReadPermissions(worksheet, model.Result);
                        break;
                    case "RolePermissions":
                        rolePermissions = ReadRolePermissions(worksheet, model.Result);
                        break;
                }
            }
        }
        catch (Exception exception) when (
            exception is IOException
                or ArgumentException
                or InvalidDataException
                or XmlException
                or OpenXmlPackageException
                or NotSupportedException)
        {
            AddError(model.Result, "Không thể đọc file Excel. Hãy kiểm tra lại nội dung file.");
        }

        if (model.Result.RowsRead == 0 && model.Result.Errors.Count == 0)
        {
            AddError(model.Result, "Worksheet không có dòng dữ liệu để nhập.");
        }

        if (model.Result.Errors.Count > 0)
        {
            return View("Index", model);
        }

        await using var transaction = await _context.Database
            .BeginTransactionAsync(cancellationToken);
        try
        {
            if (model.TableName == "Departments")
            {
                if (model.Mode == "Overwrite")
                {
                    if (await _context.Students.AnyAsync(
                            student => student.DepartmentId != null,
                            cancellationToken))
                    {
                        await RollbackAsync(transaction);
                        AddError(
                            model.Result,
                            "Không thể ghi đè Departments vì đang có sinh viên tham chiếu. " +
                            "Không có dữ liệu nào bị xóa.");
                        return View("Index", model);
                    }

                    await _context.Departments.ExecuteDeleteAsync(cancellationToken);
                }
                else if (model.TableName == "Students")
                {
                    var existingNames = await _context.Departments
                        .Select(department => department.DepartmentName)
                        .ToListAsync(cancellationToken);
                    var names = existingNames
                        .ToHashSet(StringComparer.OrdinalIgnoreCase);
                    foreach (var row in departments)
                    {
                        if (!names.Add(row.Value.DepartmentName))
                        {
                            AddError(
                                model.Result,
                                $"Dòng {row.RowNumber}: tên khoa '{row.Value.DepartmentName}' " +
                                "đã tồn tại hoặc bị lặp trong file.");
                        }
                    }
                }

                if (model.Result.Errors.Count > 0)
                {
                    await RollbackAsync(transaction);
                    return View("Index", model);
                }

                _context.Departments.AddRange(
                    departments.Select(row => row.Value));
                model.Result.RowsImported = departments.Count;
            }
            else if (model.TableName == "Students")
            {
                var existingStudentCodes = model.Mode == "Append"
                    ? (await _context.Students
                        .Select(student => student.StudentCode)
                        .ToListAsync(cancellationToken))
                        .ToHashSet(StringComparer.OrdinalIgnoreCase)
                    : new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (var row in students)
                {
                    if (model.Mode == "Append" &&
                        !existingStudentCodes.Add(row.Value.StudentCode))
                    {
                        AddError(
                            model.Result,
                            $"Dòng {row.RowNumber}: mã sinh viên '{row.Value.StudentCode}' " +
                            "đã tồn tại.");
                    }
                }

                var departmentIds = students
                    .Where(row => row.Value.DepartmentId.HasValue)
                    .Select(row => row.Value.DepartmentId!.Value)
                    .Distinct()
                    .ToArray();
                var existingDepartmentIds = await _context.Departments
                    .Where(department => departmentIds.Contains(department.DepartmentId))
                    .Select(department => department.DepartmentId)
                    .ToHashSetAsync(cancellationToken);
                foreach (var row in students)
                {
                    if (row.Value.DepartmentId is int departmentId &&
                        !existingDepartmentIds.Contains(departmentId))
                    {
                        AddError(
                            model.Result,
                            $"Dòng {row.RowNumber}: DepartmentId {departmentId} không tồn tại.");
                    }
                }

                if (model.Result.Errors.Count > 0)
                {
                    await RollbackAsync(transaction);
                    return View("Index", model);
                }

                if (model.Mode == "Overwrite")
                {
                    await _context.Students.ExecuteDeleteAsync(cancellationToken);
                }

                _context.Students.AddRange(students.Select(row => row.Value));
                model.Result.RowsImported = students.Count;
            }
            else if (model.TableName == "Permissions")
            {
                if (!await PreparePermissionsAsync(
                        permissions,
                        model.Mode,
                        model.Result,
                        cancellationToken))
                {
                    await RollbackAsync(transaction);
                    return View("Index", model);
                }

                model.Result.RowsImported = permissions.Count;
            }
            else
            {
                if (!await PrepareRolePermissionsAsync(
                        rolePermissions,
                        model.Mode,
                        model.Result,
                        cancellationToken))
                {
                    await RollbackAsync(transaction);
                    return View("Index", model);
                }

                model.Result.RowsImported = rolePermissions.Count;
            }

            await _context.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
        }
        catch (DbUpdateException)
        {
            await RollbackAsync(transaction);
            _logger.LogWarning("Excel import rolled back after a database constraint failure.");
            model.Result.RowsImported = 0;
            AddError(
                model.Result,
                "Không thể lưu dữ liệu do vi phạm ràng buộc. Toàn bộ thao tác đã được hoàn tác.");
        }
        catch (DbException)
        {
            await RollbackAsync(transaction);
            _logger.LogWarning("Excel import rolled back after a database operation failure.");
            model.Result.RowsImported = 0;
            AddError(
                model.Result,
                "Có lỗi cơ sở dữ liệu. Toàn bộ thao tác đã được hoàn tác.");
        }

        return View("Index", model);
    }

    private static List<ImportRow<Department>> ReadDepartments(
        IXLWorksheet worksheet,
        ExcelImportResultViewModel result)
    {
        var headers = ReadHeaders(
            worksheet,
            DepartmentHeaders,
            ["DepartmentName"],
            result);
        List<ImportRow<Department>> rows = [];
        if (headers is null)
        {
            return rows;
        }

        var lastRow = worksheet.LastRowUsed()?.RowNumber() ?? 1;
        if (lastRow - 1 > MaxDataRows)
        {
            AddError(result, $"File vượt quá giới hạn {MaxDataRows} dòng dữ liệu.");
            return rows;
        }

        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        for (var rowNumber = 2; rowNumber <= lastRow; rowNumber++)
        {
            var row = worksheet.Row(rowNumber);
            if (IsEmptyRow(row, headers.Values))
            {
                continue;
            }

            result.RowsRead++;
            var department = new Department
            {
                DepartmentName = ReadText(row, headers, "DepartmentName"),
                Description = headers.TryGetValue("Description", out var descriptionColumn)
                    ? NullIfWhiteSpace(row.Cell(descriptionColumn).GetString())
                    : null
            };
            AddAnnotationErrors(department, result, rowNumber);
            if (!names.Add(department.DepartmentName.Trim()))
            {
                AddError(result, $"Dòng {rowNumber}: tên khoa bị lặp trong file.");
            }

            rows.Add(new ImportRow<Department>(rowNumber, department));
        }

        return rows;
    }

    private static List<ImportRow<Student>> ReadStudents(
        IXLWorksheet worksheet,
        ExcelImportResultViewModel result)
    {
        var requiredHeaders = StudentHeaders
            .Where(header => header != "DepartmentId")
            .ToArray();
        var headers = ReadHeaders(
            worksheet,
            StudentHeaders,
            requiredHeaders,
            result);
        List<ImportRow<Student>> rows = [];
        if (headers is null)
        {
            return rows;
        }

        var lastRow = worksheet.LastRowUsed()?.RowNumber() ?? 1;
        if (lastRow - 1 > MaxDataRows)
        {
            AddError(result, $"File vượt quá giới hạn {MaxDataRows} dòng dữ liệu.");
            return rows;
        }

        var codes = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        for (var rowNumber = 2; rowNumber <= lastRow; rowNumber++)
        {
            var row = worksheet.Row(rowNumber);
            if (IsEmptyRow(row, headers.Values))
            {
                continue;
            }

            result.RowsRead++;
            var student = new Student
            {
                StudentCode = ReadText(row, headers, "StudentCode"),
                Fullname = ReadText(row, headers, "Fullname"),
                Address = ReadText(row, headers, "Address"),
                Email = ReadText(row, headers, "Email"),
                University = ReadText(row, headers, "University")
            };

            if (!TryReadInteger(row, headers, "Age", out var age))
            {
                AddError(result, $"Dòng {rowNumber}: Age phải là số nguyên.");
            }
            else
            {
                student.Age = age;
            }

            if (!TryReadDouble(row, headers, "GPA", out var gpa))
            {
                AddError(result, $"Dòng {rowNumber}: GPA phải là số.");
            }
            else
            {
                student.GPA = gpa;
            }

            if (headers.TryGetValue("DepartmentId", out var departmentColumn) &&
                !row.Cell(departmentColumn).IsEmpty())
            {
                if (TryReadInteger(row.Cell(departmentColumn), out var departmentId))
                {
                    student.DepartmentId = departmentId;
                }
                else
                {
                    AddError(result, $"Dòng {rowNumber}: DepartmentId phải là số nguyên.");
                }
            }

            if (string.IsNullOrWhiteSpace(student.StudentCode))
            {
                AddError(result, $"Dòng {rowNumber}: StudentCode không được để trống.");
            }
            else if (!codes.Add(student.StudentCode.Trim()))
            {
                AddError(result, $"Dòng {rowNumber}: StudentCode bị lặp trong file.");
            }

            student.StudentCode = student.StudentCode.Trim();
            AddAnnotationErrors(student, result, rowNumber);
            rows.Add(new ImportRow<Student>(rowNumber, student));
        }

        return rows;
    }

    private static List<ImportRow<Permission>> ReadPermissions(
        IXLWorksheet worksheet,
        ExcelImportResultViewModel result)
    {
        var headers = ReadHeaders(
            worksheet,
            PermissionHeaders,
            PermissionHeaders,
            result);
        List<ImportRow<Permission>> rows = [];
        if (headers is null)
        {
            return rows;
        }

        var lastRow = worksheet.LastRowUsed()?.RowNumber() ?? 1;
        if (lastRow - 1 > MaxDataRows)
        {
            AddError(result, $"File vượt quá giới hạn {MaxDataRows} dòng dữ liệu.");
            return rows;
        }

        var keys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        for (var rowNumber = 2; rowNumber <= lastRow; rowNumber++)
        {
            var row = worksheet.Row(rowNumber);
            if (IsEmptyRow(row, headers.Values))
            {
                continue;
            }

            result.RowsRead++;
            var permission = new Permission
            {
                Key = ReadText(row, headers, "Key"),
                Name = ReadText(row, headers, "Name"),
                Description = ReadText(row, headers, "Description")
            };

            if (string.IsNullOrWhiteSpace(permission.Key))
            {
                AddError(result, $"Dòng {rowNumber}: Key không được để trống.");
            }
            else if (!keys.Add(permission.Key))
            {
                AddError(result, $"Dòng {rowNumber}: Key bị lặp trong file.");
            }

            if (string.IsNullOrWhiteSpace(permission.Name))
            {
                AddError(result, $"Dòng {rowNumber}: Name không được để trống.");
            }

            if (string.IsNullOrWhiteSpace(permission.Description))
            {
                AddError(result, $"Dòng {rowNumber}: Description không được để trống.");
            }

            if (permission.Key.Length > 128)
            {
                AddError(result, $"Dòng {rowNumber}: Key không được vượt quá 128 ký tự.");
            }

            if (permission.Name.Length > 150)
            {
                AddError(result, $"Dòng {rowNumber}: Name không được vượt quá 150 ký tự.");
            }

            if (permission.Description.Length > 400)
            {
                AddError(result, $"Dòng {rowNumber}: Description không được vượt quá 400 ký tự.");
            }

            rows.Add(new ImportRow<Permission>(rowNumber, permission));
        }

        return rows;
    }

    private static List<ImportRow<RolePermission>> ReadRolePermissions(
        IXLWorksheet worksheet,
        ExcelImportResultViewModel result)
    {
        var headers = ReadHeaders(
            worksheet,
            RolePermissionHeaders,
            RolePermissionHeaders,
            result);
        List<ImportRow<RolePermission>> rows = [];
        if (headers is null)
        {
            return rows;
        }

        var lastRow = worksheet.LastRowUsed()?.RowNumber() ?? 1;
        if (lastRow - 1 > MaxDataRows)
        {
            AddError(result, $"File vượt quá giới hạn {MaxDataRows} dòng dữ liệu.");
            return rows;
        }

        var pairs = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        for (var rowNumber = 2; rowNumber <= lastRow; rowNumber++)
        {
            var row = worksheet.Row(rowNumber);
            if (IsEmptyRow(row, headers.Values))
            {
                continue;
            }

            result.RowsRead++;
            var rolePermission = new RolePermission
            {
                RoleId = ReadText(row, headers, "RoleId"),
                PermissionKey = ReadText(row, headers, "PermissionKey")
            };

            if (string.IsNullOrWhiteSpace(rolePermission.RoleId))
            {
                AddError(result, $"Dòng {rowNumber}: RoleId không được để trống.");
            }
            else if (rolePermission.RoleId.Length > 450)
            {
                AddError(result, $"Dòng {rowNumber}: RoleId không được vượt quá 450 ký tự.");
            }

            if (string.IsNullOrWhiteSpace(rolePermission.PermissionKey))
            {
                AddError(result, $"Dòng {rowNumber}: PermissionKey không được để trống.");
            }
            else if (rolePermission.PermissionKey.Length > 128)
            {
                AddError(result, $"Dòng {rowNumber}: PermissionKey không được vượt quá 128 ký tự.");
            }

            if (!string.IsNullOrWhiteSpace(rolePermission.RoleId) &&
                !string.IsNullOrWhiteSpace(rolePermission.PermissionKey) &&
                !pairs.Add(RolePermissionPairKey(
                    rolePermission.RoleId,
                    rolePermission.PermissionKey)))
            {
                AddError(result, $"Dòng {rowNumber}: cặp RoleId/PermissionKey bị lặp trong file.");
            }

            rows.Add(new ImportRow<RolePermission>(rowNumber, rolePermission));
        }

        return rows;
    }

    private async Task<bool> PreparePermissionsAsync(
        IReadOnlyCollection<ImportRow<Permission>> rows,
        string mode,
        ExcelImportResultViewModel result,
        CancellationToken cancellationToken)
    {
        var existing = await _context.Permissions.ToListAsync(cancellationToken);
        var incomingKeys = rows
            .Select(row => row.Value.Key)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        var existingByKey = existing.ToDictionary(
            permission => permission.Key,
            StringComparer.OrdinalIgnoreCase);

        if (mode == "Append")
        {
            foreach (var row in rows)
            {
                if (existingByKey.ContainsKey(row.Value.Key))
                {
                    AddError(
                        result,
                        $"Dòng {row.RowNumber}: Permission Key '{row.Value.Key}' đã tồn tại.");
                }
            }

            if (result.Errors.Count > 0)
            {
                return false;
            }

            _context.Permissions.AddRange(rows.Select(row => row.Value));
            return true;
        }

        var assignedKeys = await _context.RolePermissions
            .Select(rolePermission => rolePermission.PermissionKey)
            .ToListAsync(cancellationToken);
        foreach (var assignedKey in assignedKeys)
        {
            if (!incomingKeys.Contains(assignedKey))
            {
                AddError(
                    result,
                    $"Không thể ghi đè Permissions vì Permission '{assignedKey}' " +
                    "đang được RolePermissions tham chiếu. Không có dữ liệu nào bị xóa.");
            }
        }

        if (result.Errors.Count > 0)
        {
            return false;
        }

        foreach (var row in rows)
        {
            if (existingByKey.TryGetValue(row.Value.Key, out var current))
            {
                current.Name = row.Value.Name;
                current.Description = row.Value.Description;
                row.Value.Key = current.Key;
            }
            else
            {
                _context.Permissions.Add(row.Value);
            }
        }

        _context.Permissions.RemoveRange(
            existing.Where(permission => !incomingKeys.Contains(permission.Key)));
        return true;
    }

    private async Task<bool> PrepareRolePermissionsAsync(
        IReadOnlyCollection<ImportRow<RolePermission>> rows,
        string mode,
        ExcelImportResultViewModel result,
        CancellationToken cancellationToken)
    {
        var roles = await _context.Roles
            .AsNoTracking()
            .Select(role => new { role.Id, role.NormalizedName })
            .ToListAsync(cancellationToken);
        var rolesById = roles.ToDictionary(
            role => role.Id,
            StringComparer.OrdinalIgnoreCase);
        var permissionKeys = (await _context.Permissions
                .Select(permission => permission.Key)
                .ToListAsync(cancellationToken))
            .ToDictionary(key => key, StringComparer.OrdinalIgnoreCase);

        foreach (var row in rows)
        {
            if (rolesById.TryGetValue(row.Value.RoleId, out var role))
            {
                row.Value.RoleId = role.Id;
            }
            else
            {
                AddError(
                    result,
                    $"Dòng {row.RowNumber}: RoleId '{row.Value.RoleId}' không tồn tại.");
            }

            if (permissionKeys.TryGetValue(row.Value.PermissionKey, out var key))
            {
                row.Value.PermissionKey = key;
            }
            else
            {
                AddError(
                    result,
                    $"Dòng {row.RowNumber}: PermissionKey '{row.Value.PermissionKey}' không tồn tại.");
            }
        }

        if (result.Errors.Count > 0)
        {
            return false;
        }

        var incomingPairs = rows
            .Select(row => RolePermissionPairKey(row.Value.RoleId, row.Value.PermissionKey))
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        if (mode == "Append")
        {
            var existingPairs = (await _context.RolePermissions
                    .Select(rolePermission => new
                    {
                        rolePermission.RoleId,
                        rolePermission.PermissionKey
                    })
                    .ToListAsync(cancellationToken))
                .Select(pair => RolePermissionPairKey(pair.RoleId, pair.PermissionKey))
                .ToHashSet(StringComparer.OrdinalIgnoreCase);
            foreach (var row in rows)
            {
                if (existingPairs.Contains(
                        RolePermissionPairKey(row.Value.RoleId, row.Value.PermissionKey)))
                {
                    AddError(
                        result,
                        $"Dòng {row.RowNumber}: liên kết RoleId/PermissionKey đã tồn tại.");
                }
            }

            if (result.Errors.Count > 0)
            {
                return false;
            }

            _context.RolePermissions.AddRange(rows.Select(row => row.Value));
            return true;
        }

        var adminRoleIds = roles
            .Where(role => string.Equals(
                role.NormalizedName,
                "ADMIN",
                StringComparison.Ordinal))
            .Select(role => role.Id)
            .ToArray();
        var existingAdminPairs = await _context.RolePermissions
            .Where(rolePermission => adminRoleIds.Contains(rolePermission.RoleId))
            .Select(rolePermission => new
            {
                rolePermission.RoleId,
                rolePermission.PermissionKey
            })
            .ToListAsync(cancellationToken);
        foreach (var adminPair in existingAdminPairs)
        {
            if (!incomingPairs.Contains(
                    RolePermissionPairKey(
                        adminPair.RoleId,
                        adminPair.PermissionKey)))
            {
                AddError(
                    result,
                    "Không thể ghi đè RolePermissions vì file sẽ xóa liên kết quyền " +
                    "đang có của Admin. Không có dữ liệu nào bị xóa.");
            }
        }

        if (result.Errors.Count > 0)
        {
            return false;
        }

        await _context.RolePermissions.ExecuteDeleteAsync(cancellationToken);
        _context.RolePermissions.AddRange(rows.Select(row => row.Value));
        return true;
    }

    private static string RolePermissionPairKey(string roleId, string permissionKey) =>
        $"{roleId}\0{permissionKey}";

    private static Dictionary<string, int>? ReadHeaders(
        IXLWorksheet worksheet,
        IEnumerable<string> allowedHeaders,
        IEnumerable<string> requiredHeaders,
        ExcelImportResultViewModel result)
    {
        var lastColumn = worksheet.LastColumnUsed()?.ColumnNumber() ?? 0;
        if (lastColumn == 0)
        {
            AddError(result, "Worksheet trống, không tìm thấy dòng tiêu đề.");
            return null;
        }

        if (lastColumn > MaxColumns)
        {
            AddError(result, $"File vượt quá giới hạn {MaxColumns} cột.");
            return null;
        }

        var allowed = allowedHeaders.ToHashSet(StringComparer.OrdinalIgnoreCase);
        var headers = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        for (var column = 1; column <= lastColumn; column++)
        {
            var header = worksheet.Cell(1, column).GetString().Trim();
            if (string.IsNullOrEmpty(header))
            {
                var lastRow = worksheet.LastRowUsed()?.RowNumber() ?? 1;
                for (var row = 2; row <= lastRow; row++)
                {
                    if (!worksheet.Cell(row, column).IsEmpty())
                    {
                        AddError(
                            result,
                            $"Cột {column} có dữ liệu nhưng chưa có tiêu đề.");
                        break;
                    }
                }

                continue;
            }

            if (!allowed.Contains(header))
            {
                AddError(result, $"Cột '{header}' không được hỗ trợ.");
                continue;
            }

            if (!headers.TryAdd(header, column))
            {
                AddError(result, $"Cột '{header}' bị lặp.");
            }
        }

        foreach (var required in requiredHeaders)
        {
            if (!headers.ContainsKey(required))
            {
                AddError(result, $"Thiếu cột bắt buộc '{required}'.");
            }
        }

        return result.Errors.Count == 0 ? headers : null;
    }

    private static bool IsEmptyRow(
        IXLRow row,
        IEnumerable<int> dataColumns) =>
        dataColumns.All(column => row.Cell(column).IsEmpty());

    private static string ReadText(
        IXLRow row,
        IReadOnlyDictionary<string, int> headers,
        string header) =>
        row.Cell(headers[header]).GetString().Trim();

    private static bool TryReadInteger(
        IXLRow row,
        IReadOnlyDictionary<string, int> headers,
        string header,
        out int value) =>
        TryReadInteger(row.Cell(headers[header]), out value);

    private static bool TryReadInteger(IXLCell cell, out int value)
    {
        if (cell.TryGetValue(out value))
        {
            return true;
        }

        return int.TryParse(
            cell.GetString().Trim(),
            NumberStyles.Integer,
            CultureInfo.InvariantCulture,
            out value);
    }

    private static bool TryReadDouble(
        IXLRow row,
        IReadOnlyDictionary<string, int> headers,
        string header,
        out double value)
    {
        var cell = row.Cell(headers[header]);
        if (cell.TryGetValue(out value))
        {
            return double.IsFinite(value);
        }

        return double.TryParse(
                cell.GetString().Trim(),
                NumberStyles.Float,
                CultureInfo.InvariantCulture,
                out value)
            && double.IsFinite(value);
    }

    private static string? NullIfWhiteSpace(string value) =>
        string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    private static void AddAnnotationErrors<T>(
        T model,
        ExcelImportResultViewModel result,
        int rowNumber) where T : class
    {
        var validationResults = new List<ValidationResult>();
        Validator.TryValidateObject(
            model,
            new ValidationContext(model),
            validationResults,
            validateAllProperties: true);
        foreach (var validationResult in validationResults)
        {
            AddError(
                result,
                $"Dòng {rowNumber}: {validationResult.ErrorMessage ?? "Dữ liệu không hợp lệ."}");
        }
    }

    private static void AddError(ExcelImportResultViewModel result, string error)
    {
        if (result.Errors.Count < MaxDisplayedErrors)
        {
            result.Errors.Add(error);
        }
        else if (result.Errors.Count == MaxDisplayedErrors)
        {
            result.Errors.Add("Đã giới hạn số lỗi hiển thị ở 100 dòng.");
        }
    }

    private static async Task RollbackAsync(IDbContextTransaction transaction) =>
        await transaction.RollbackAsync(CancellationToken.None);

    private sealed record ImportRow<T>(int RowNumber, T Value);
}
