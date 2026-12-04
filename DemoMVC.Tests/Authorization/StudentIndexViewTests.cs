using DemoMVC.Models;
using DemoMVC.Tests.Infrastructure;
using Microsoft.AspNetCore.Mvc.Rendering;
using Xunit;

namespace DemoMVC.Tests.Authorization;

public sealed class StudentIndexViewTests
    : IClassFixture<DemoMvcWebApplicationFactory>
{
    private readonly DemoMvcWebApplicationFactory _factory;

    public StudentIndexViewTests(DemoMvcWebApplicationFactory factory)
    {
        _factory = factory;
    }

    [Fact]
    public async Task UserSeesStudentReadActionsButNotWriteActions()
    {
        var html = await RenderForRoleAsync("User");

        Assert.Contains(
            "class=\"btn btn-info btn-sm btn-details-student\"",
            html);
        Assert.DoesNotContain("id=\"btnOpenCreateStudentModal\"", html);
        Assert.DoesNotContain(
            "class=\"btn btn-warning btn-sm btn-edit-student\"",
            html);
        Assert.DoesNotContain(
            "class=\"btn btn-danger btn-sm btn-delete-student\"",
            html);
        Assert.Contains("id=\"studentSearch\"", html);
        Assert.Contains("id=\"studentDepartmentFilter\"", html);
        Assert.Contains("aria-label=\"Student pagination\"", html);
        Assert.Contains("id=\"studentModalContainer\"", html);
        Assert.Contains("X-Requested-With", html);
        Assert.Contains("detailsStudentModal", html);
    }

    [Theory]
    [InlineData("Admin")]
    [InlineData("Manager")]
    public async Task AdminAndManagerSeeStudentCrudActions(string role)
    {
        var html = await RenderForRoleAsync(role);

        Assert.Contains(
            "class=\"btn btn-info btn-sm btn-details-student\"",
            html);
        Assert.Contains("id=\"btnOpenCreateStudentModal\"", html);
        Assert.Contains(
            "class=\"btn btn-warning btn-sm btn-edit-student\"",
            html);
        Assert.Contains(
            "class=\"btn btn-danger btn-sm btn-delete-student\"",
            html);
    }

    private Task<string> RenderForRoleAsync(string role)
    {
        var model = new PagedResult<Student>
        {
            Items =
            [
                new Student
                {
                    Id = 1,
                    StudentCode = "2821050001",
                    Fullname = "Test Student",
                    Email = "student@example.test",
                    University = "Test University",
                    Department = new Department
                    {
                        DepartmentId = 1,
                        DepartmentName = "Test Department"
                    }
                }
            ],
            PageNumber = 1,
            PageSize = 10,
            TotalRecords = 1,
            TotalPages = 1
        };

        return RazorViewRenderer.RenderAsync(
            _factory.Services,
            "Student",
            "/Views/Student/Index.cshtml",
            model,
            role,
            viewData =>
            {
                viewData["Departments"] = new SelectList(
                    Array.Empty<Department>(),
                    "DepartmentId",
                    "DepartmentName");
                viewData["Keyword"] = string.Empty;
                viewData["DepartmentId"] = null;
            });
    }
}
