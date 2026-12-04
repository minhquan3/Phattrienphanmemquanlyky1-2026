using DemoMVC.Data;
using DemoMVC.Models.Administration;
using DemoMVC.Models.Authorization;
using DemoMVC.Services.Authorization;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace DemoMVC.Controllers;

[Authorize(Policy = PermissionPolicyProvider.AdminPolicy)]
public sealed class PermissionsController : Controller
{
    private readonly ApplicationDbContext _dbContext;
    private readonly RoleManager<IdentityRole> _roleManager;

    public PermissionsController(
        ApplicationDbContext dbContext,
        RoleManager<IdentityRole> roleManager)
    {
        _dbContext = dbContext;
        _roleManager = roleManager;
    }

    [HttpGet]
    public async Task<IActionResult> Index()
    {
        var roles = await _roleManager.Roles
            .OrderBy(role => role.Name)
            .Select(role => new RolePermissionSummaryViewModel
            {
                RoleId = role.Id,
                RoleName = role.Name ?? string.Empty
            })
            .ToListAsync();

        return View(roles);
    }

    [HttpGet]
    public async Task<IActionResult> Manage(string? roleId)
    {
        if (string.IsNullOrWhiteSpace(roleId))
        {
            return NotFound();
        }

        var role = await _roleManager.FindByIdAsync(roleId);
        if (role is null)
        {
            return NotFound();
        }

        var assignedKeys = await _dbContext.RolePermissions
            .Where(rolePermission => rolePermission.RoleId == role.Id)
            .Select(rolePermission => rolePermission.PermissionKey)
            .ToListAsync();
        return View(await BuildModelAsync(role.Id, role.Name ?? string.Empty, assignedKeys));
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Manage(RolePermissionAssignmentViewModel model)
    {
        if (string.IsNullOrWhiteSpace(model.RoleId))
        {
            return NotFound();
        }

        var role = await _roleManager.FindByIdAsync(model.RoleId);
        if (role is null)
        {
            return NotFound();
        }

        var selectedKeys = (model.SelectedPermissionKeys ?? [])
            .Where(key => !string.IsNullOrWhiteSpace(key))
            .Distinct(StringComparer.Ordinal)
            .ToArray();
        if (selectedKeys.Length > PermissionCatalog.All.Count)
        {
            ModelState.AddModelError(
                nameof(model.SelectedPermissionKeys),
                "Số quyền được chọn vượt quá danh mục hiện có.");
            return View(await BuildModelAsync(
                role.Id,
                role.Name ?? string.Empty,
                selectedKeys.Where(key =>
                    PermissionCatalog.All.Any(permission => permission.Key == key))));
        }

        var availableKeys = await _dbContext.Permissions
            .Where(permission => selectedKeys.Contains(permission.Key))
            .Select(permission => permission.Key)
            .ToArrayAsync();
        if (availableKeys.Length != selectedKeys.Length)
        {
            ModelState.AddModelError(
                nameof(model.SelectedPermissionKeys),
                "Một hoặc nhiều quyền được chọn không tồn tại.");
        }

        if (!ModelState.IsValid)
        {
            return View(await BuildModelAsync(
                role.Id,
                role.Name ?? string.Empty,
                selectedKeys));
        }

        var selectedKeySet = selectedKeys.ToHashSet(StringComparer.Ordinal);
        var existingAssignments = await _dbContext.RolePermissions
            .Where(rolePermission => rolePermission.RoleId == role.Id)
            .ToListAsync();
        var assignmentsToRemove = existingAssignments
            .Where(assignment => !selectedKeySet.Contains(assignment.PermissionKey))
            .ToArray();
        var existingKeySet = existingAssignments
            .Select(assignment => assignment.PermissionKey)
            .ToHashSet(StringComparer.Ordinal);

        await using var transaction = await _dbContext.Database.BeginTransactionAsync();
        _dbContext.RolePermissions.RemoveRange(assignmentsToRemove);
        foreach (var key in selectedKeys.Where(key => !existingKeySet.Contains(key)))
        {
            _dbContext.RolePermissions.Add(new RolePermission
            {
                RoleId = role.Id,
                PermissionKey = key
            });
        }

        await _dbContext.SaveChangesAsync();
        await transaction.CommitAsync();

        TempData["StatusMessage"] = "Quyền của Role đã được cập nhật và có hiệu lực ngay.";
        return RedirectToAction(nameof(Index));
    }

    private async Task<RolePermissionAssignmentViewModel> BuildModelAsync(
        string roleId,
        string roleName,
        IEnumerable<string> selectedKeys)
    {
        var selected = selectedKeys.ToHashSet(StringComparer.Ordinal);
        var permissions = await _dbContext.Permissions
            .AsNoTracking()
            .OrderBy(permission => permission.Key)
            .Select(permission => new PermissionOptionViewModel
            {
                Key = permission.Key,
                Name = permission.Name,
                Description = permission.Description,
                Selected = selected.Contains(permission.Key)
            })
            .ToListAsync();

        return new RolePermissionAssignmentViewModel
        {
            RoleId = roleId,
            RoleName = roleName,
            SelectedPermissionKeys = selected.ToList(),
            Permissions = permissions
        };
    }
}
