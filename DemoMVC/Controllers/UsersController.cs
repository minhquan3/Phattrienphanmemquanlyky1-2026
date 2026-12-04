using DemoMVC.Data;
using DemoMVC.Models;
using DemoMVC.Models.Administration;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using DemoMVC.Services.Authorization;

namespace DemoMVC.Controllers;

[Authorize(Policy = PermissionPolicyProvider.AdminPolicy)]
public sealed class UsersController : Controller
{
    private const string AdminRole = "Admin";

    private readonly UserManager<ApplicationUser> _userManager;
    private readonly RoleManager<IdentityRole> _roleManager;
    private readonly ApplicationDbContext _dbContext;

    public UsersController(
        UserManager<ApplicationUser> userManager,
        RoleManager<IdentityRole> roleManager,
        ApplicationDbContext dbContext)
    {
        _userManager = userManager;
        _roleManager = roleManager;
        _dbContext = dbContext;
    }

    [HttpGet]
    public async Task<IActionResult> Index(string? searchTerm)
    {
        var term = searchTerm?.Trim() ?? string.Empty;
        var usersQuery = _userManager.Users.AsNoTracking();
        if (!string.IsNullOrWhiteSpace(term))
        {
            usersQuery = usersQuery.Where(user =>
                (user.Email != null && user.Email.Contains(term)) ||
                (user.UserName != null && user.UserName.Contains(term)));
        }

        var users = await usersQuery
            .OrderBy(user => user.Email)
            .Take(200)
            .ToListAsync();
        var summaries = new List<UserSummaryViewModel>(users.Count);
        foreach (var user in users)
        {
            summaries.Add(new UserSummaryViewModel
            {
                Id = user.Id,
                Email = user.Email ?? user.UserName ?? string.Empty,
                Roles = (await _userManager.GetRolesAsync(user)).ToArray()
            });
        }

        return View(new UserListViewModel
        {
            SearchTerm = term,
            Users = summaries
        });
    }

    [HttpGet]
    public async Task<IActionResult> EditRoles(string? id)
    {
        if (string.IsNullOrWhiteSpace(id))
        {
            return NotFound();
        }

        var user = await _userManager.FindByIdAsync(id);
        if (user is null)
        {
            return NotFound();
        }

        var currentRoles = await _userManager.GetRolesAsync(user);
        var currentRoleIds = await _roleManager.Roles
            .Where(role => currentRoles.Contains(role.Name!))
            .Select(role => role.Id)
            .ToArrayAsync();
        return View(await BuildAssignmentModelAsync(
            user.Id,
            user.Email ?? user.UserName ?? string.Empty,
            currentRoleIds));
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> EditRoles(UserRoleAssignmentViewModel model)
    {
        if (string.IsNullOrWhiteSpace(model.UserId))
        {
            return NotFound();
        }

        var user = await _userManager.FindByIdAsync(model.UserId);
        if (user is null)
        {
            return NotFound();
        }

        if (string.Equals(
            user.Id,
            _userManager.GetUserId(User),
            StringComparison.Ordinal))
        {
            TempData["ErrorMessage"] = "Không thể tự thay đổi Role của chính mình.";
            return RedirectToAction(nameof(Index));
        }

        var selectedRoleIds = (model.SelectedRoleIds ?? [])
            .Where(id => !string.IsNullOrWhiteSpace(id))
            .Distinct(StringComparer.Ordinal)
            .ToArray();
        var allRoles = await _roleManager.Roles.ToListAsync();
        var selectedRoles = allRoles
            .Where(role => selectedRoleIds.Contains(role.Id, StringComparer.Ordinal))
            .ToList();
        if (selectedRoles.Count != selectedRoleIds.Length)
        {
            ModelState.AddModelError(
                nameof(model.SelectedRoleIds),
                "Một hoặc nhiều Role được chọn không tồn tại.");
        }

        var currentRoles = await _userManager.GetRolesAsync(user);
        var currentAdmin = currentRoles.Contains(AdminRole, StringComparer.OrdinalIgnoreCase);
        var keepsAdmin = selectedRoles.Any(role =>
            string.Equals(role.Name, AdminRole, StringComparison.OrdinalIgnoreCase));
        if (currentAdmin && !keepsAdmin && !await HasOtherActiveAdminAsync(user.Id))
        {
            ModelState.AddModelError(
                nameof(model.SelectedRoleIds),
                "Không thể thu hồi Role Admin của Admin cuối cùng đang hoạt động.");
        }

        if (!ModelState.IsValid)
        {
            return View(await BuildAssignmentModelAsync(
                user.Id,
                user.Email ?? user.UserName ?? string.Empty,
                selectedRoleIds));
        }

        var selectedRoleNames = selectedRoles
            .Select(role => role.Name!)
            .ToArray();
        var rolesToAdd = selectedRoleNames
            .Except(currentRoles, StringComparer.OrdinalIgnoreCase)
            .ToArray();
        var rolesToRemove = currentRoles
            .Except(selectedRoleNames, StringComparer.OrdinalIgnoreCase)
            .ToArray();

        await using var transaction = await _dbContext.Database.BeginTransactionAsync();
        var addResult = await _userManager.AddToRolesAsync(user, rolesToAdd);
        if (!addResult.Succeeded)
        {
            await transaction.RollbackAsync();
            AddIdentityErrors(addResult);
            return View(await BuildAssignmentModelAsync(
                user.Id,
                user.Email ?? user.UserName ?? string.Empty,
                selectedRoleIds));
        }

        var removeResult = await _userManager.RemoveFromRolesAsync(user, rolesToRemove);
        if (!removeResult.Succeeded)
        {
            await transaction.RollbackAsync();
            AddIdentityErrors(removeResult);
            return View(await BuildAssignmentModelAsync(
                user.Id,
                user.Email ?? user.UserName ?? string.Empty,
                selectedRoleIds));
        }

        await transaction.CommitAsync();
        TempData["StatusMessage"] = "Cập nhật Role người dùng thành công.";
        return RedirectToAction(nameof(Index));
    }

    private async Task<bool> HasOtherActiveAdminAsync(string userId)
    {
        var admins = await _userManager.GetUsersInRoleAsync(AdminRole);
        return admins.Any(admin =>
            admin.Id != userId &&
            admin.EmailConfirmed &&
            (!admin.LockoutEnabled ||
             admin.LockoutEnd is null ||
             admin.LockoutEnd <= DateTimeOffset.UtcNow));
    }

    private async Task<UserRoleAssignmentViewModel> BuildAssignmentModelAsync(
        string userId,
        string email,
        IEnumerable<string> selectedRoleIds)
    {
        var selectedIds = selectedRoleIds.ToHashSet(StringComparer.Ordinal);
        var roles = await _roleManager.Roles
            .OrderBy(role => role.Name)
            .ToListAsync();

        return new UserRoleAssignmentViewModel
        {
            UserId = userId,
            Email = email,
            SelectedRoleIds = roles
                .Where(role => selectedIds.Contains(role.Id))
                .Select(role => role.Id)
                .ToList(),
            AvailableRoles = roles.Select(role => new RoleOptionViewModel
            {
                Id = role.Id,
                Name = role.Name ?? string.Empty,
                Selected = selectedIds.Contains(role.Id)
            }).ToArray()
        };
    }

    private void AddIdentityErrors(IdentityResult result)
    {
        foreach (var error in result.Errors)
        {
            ModelState.AddModelError(string.Empty, error.Description);
        }
    }
}
