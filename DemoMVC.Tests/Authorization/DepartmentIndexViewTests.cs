using DemoMVC.Models;
using DemoMVC.Tests.Infrastructure;
using Xunit;

namespace DemoMVC.Tests.Authorization;

public sealed class DepartmentIndexViewTests
    : IClassFixture<DemoMvcWebApplicationFactory>
{
    private readonly DemoMvcWebApplicationFactory _factory;

    public DepartmentIndexViewTests(DemoMvcWebApplicationFactory factory)
    {
        _factory = factory;
    }

    [Fact]
    public async Task UserSeesDepartmentReadActionsButNotWriteActions()
    {
        var html = await RenderForRoleAsync("User");

        Assert.Contains(
            "class=\"btn btn-info btn-sm btn-details-department\"",
            html);
        Assert.DoesNotContain("id=\"btnOpenCreateDepartmentModal\"", html);
        Assert.DoesNotContain(
            "class=\"btn btn-warning btn-sm btn-edit-department\"",
            html);
        Assert.DoesNotContain(
            "class=\"btn btn-danger btn-sm btn-delete-department\"",
            html);
        Assert.Contains("id=\"departmentSearch\"", html);
        Assert.Contains("aria-label=\"Department pagination\"", html);
        Assert.Contains("id=\"departmentModalContainer\"", html);
        Assert.Contains("X-Requested-With", html);
        Assert.Contains("detailsDepartmentModal", html);
    }

    [Theory]
    [InlineData("Admin")]
    [InlineData("Manager")]
    public async Task AdminAndManagerSeeDepartmentCrudActions(string role)
    {
        var html = await RenderForRoleAsync(role);

        Assert.Contains(
            "class=\"btn btn-info btn-sm btn-details-department\"",
            html);
        Assert.Contains("id=\"btnOpenCreateDepartmentModal\"", html);
        Assert.Contains(
            "class=\"btn btn-warning btn-sm btn-edit-department\"",
            html);
        Assert.Contains(
            "class=\"btn btn-danger btn-sm btn-delete-department\"",
            html);
    }

    private Task<string> RenderForRoleAsync(string role)
    {
        var model = new PagedResult<Department>
        {
            Items =
            [
                new Department
                {
                    DepartmentId = 1,
                    DepartmentName = "Test Department",
                    Description = "Authorization test"
                }
            ],
            PageNumber = 1,
            PageSize = 10,
            TotalRecords = 1,
            TotalPages = 1,
            SearchTerm = string.Empty
        };

        return RazorViewRenderer.RenderAsync(
            _factory.Services,
            "Departments",
            "/Views/Departments/Index.cshtml",
            model,
            role);
    }
}
