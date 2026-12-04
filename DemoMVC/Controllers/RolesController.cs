using DemoMVC.Models.Administration;
using DemoMVC.Models;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using DemoMVC.Services.Authorization;

namespace DemoMVC.Controllers;

[Authorize(Policy = PermissionPolicyProvider.AdminPolicy)]
public sealed class RolesController : Controller
{
    private static readonly HashSet<string> SystemRoles =
        new(StringComparer.OrdinalIgnoreCase) { "Admin", "Manager", "User" };

    private readonly RoleManager<IdentityRole> _roleManager;
    private readonly UserManager<ApplicationUser> _userManager;

    public RolesController(
        RoleManager<IdentityRole> roleManager,
        UserManager<ApplicationUser> userManager)
    {
        _roleManager = roleManager;
        _userManager = userManager;
    }

    [HttpGet]
    public async Task<IActionResult> Index()
    {
        var roles = new List<RoleSummaryViewModel>();
        foreach (var role in _roleManager.Roles.OrderBy(role => role.Name))
        {
            roles.Add(new RoleSummaryViewModel
            {
                Id = role.Id,
                Name = role.Name ?? string.Empty,
                UserCount = (await _userManager.GetUsersInRoleAsync(role.Name ?? string.Empty)).Count
            });
        }

        return View(roles);
    }

    [HttpGet]
    public IActionResult Create()
    {
        return View(new RoleFormViewModel());
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Create(RoleFormViewModel model)
    {
        model.Name = model.Name?.Trim() ?? string.Empty;
        if (!ModelState.IsValid)
        {
            return View(model);
        }

        if (await _roleManager.RoleExistsAsync(model.Name))
        {
            ModelState.AddModelError(nameof(model.Name), "Tên Role đã tồn tại.");
            return View(model);
        }

        var result = await _roleManager.CreateAsync(new IdentityRole(model.Name));
        if (!result.Succeeded)
        {
            AddIdentityErrors(result);
            return View(model);
        }

        TempData["StatusMessage"] = "Tạo Role thành công.";
        return RedirectToAction(nameof(Index));
    }

    [HttpGet]
    public async Task<IActionResult> Edit(string? id)
    {
        if (string.IsNullOrWhiteSpace(id))
        {
            return NotFound();
        }

        var role = await _roleManager.FindByIdAsync(id);
        if (role is null)
        {
            return NotFound();
        }

        return View(new RoleFormViewModel { Id = role.Id, Name = role.Name ?? string.Empty });
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Edit(RoleFormViewModel model)
    {
        model.Name = model.Name?.Trim() ?? string.Empty;
        if (!ModelState.IsValid)
        {
            return View(model);
        }

        var role = await _roleManager.FindByIdAsync(model.Id ?? string.Empty);
        if (role is null)
        {
            return NotFound();
        }

        if (IsSystemRole(role.Name))
        {
            ModelState.AddModelError(string.Empty, "Không thể đổi tên Role hệ thống.");
            return View(model);
        }

        var existingRole = await _roleManager.FindByNameAsync(model.Name);
        if (existingRole is not null && existingRole.Id != role.Id)
        {
            ModelState.AddModelError(nameof(model.Name), "Tên Role đã tồn tại.");
            return View(model);
        }

        role.Name = model.Name;
        var result = await _roleManager.UpdateAsync(role);
        if (!result.Succeeded)
        {
            AddIdentityErrors(result);
            return View(model);
        }

        TempData["StatusMessage"] = "Cập nhật Role thành công.";
        return RedirectToAction(nameof(Index));
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Delete(string? id)
    {
        if (string.IsNullOrWhiteSpace(id))
        {
            return NotFound();
        }

        var role = await _roleManager.FindByIdAsync(id);
        if (role is null)
        {
            return NotFound();
        }

        if (IsSystemRole(role.Name))
        {
            TempData["ErrorMessage"] = "Không thể xóa Role hệ thống.";
            return RedirectToAction(nameof(Index));
        }

        var users = await _userManager.GetUsersInRoleAsync(role.Name ?? string.Empty);
        if (users.Count != 0)
        {
            TempData["ErrorMessage"] = "Không thể xóa Role đang được gán cho người dùng.";
            return RedirectToAction(nameof(Index));
        }

        var result = await _roleManager.DeleteAsync(role);
        if (!result.Succeeded)
        {
            TempData["ErrorMessage"] = "Không thể xóa Role.";
            return RedirectToAction(nameof(Index));
        }

        TempData["StatusMessage"] = "Xóa Role thành công.";
        return RedirectToAction(nameof(Index));
    }

    private void AddIdentityErrors(IdentityResult result)
    {
        foreach (var error in result.Errors)
        {
            ModelState.AddModelError(string.Empty, error.Description);
        }
    }

    private static bool IsSystemRole(string? roleName) =>
        roleName is not null && SystemRoles.Contains(roleName);
}
