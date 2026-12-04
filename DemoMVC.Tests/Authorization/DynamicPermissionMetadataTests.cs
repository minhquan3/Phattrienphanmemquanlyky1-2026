using System.Reflection;
using DemoMVC.Controllers;
using DemoMVC.Services.Authorization;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Authorization.Infrastructure;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;
using Xunit;

namespace DemoMVC.Tests.Authorization;

public sealed class DynamicPermissionMetadataTests
{
    [Fact]
    public void EveryControllerActionHasAnExplicitAccessClassification()
    {
        var unclassifiedActions = GetControllerActions()
            .Where(action =>
                action.Method.GetCustomAttribute<AllowAnonymousAttribute>() is null &&
                action.Method.GetCustomAttribute<RequirePermissionAttribute>() is null &&
                action.Method.GetCustomAttribute<AuthorizeAttribute>() is null &&
                action.Controller.GetCustomAttribute<AuthorizeAttribute>() is null)
            .Select(action => $"{action.Controller.Name}.{action.Method.Name}")
            .ToArray();

        Assert.Empty(unclassifiedActions);
    }

    [Fact]
    public void DynamicPermissionAttributesReferToCatalogEntries()
    {
        var catalogKeys = PermissionCatalog.All
            .Select(permission => permission.Key)
            .ToHashSet(StringComparer.Ordinal);
        var unknownKeys = GetControllerActions()
            .Select(action => action.Method.GetCustomAttribute<RequirePermissionAttribute>())
            .Where(attribute => attribute is not null)
            .Select(attribute => attribute!.Policy![PermissionPolicyProvider.PermissionPolicyPrefix.Length..])
            .Where(key => !catalogKeys.Contains(key))
            .ToArray();

        Assert.Empty(unknownKeys);
    }

    [Fact]
    public async Task NamedPermissionPolicyCreatesServerAuthorizationRequirement()
    {
        var provider = new PermissionPolicyProvider(
            Options.Create(new AuthorizationOptions()));

        var policy = await provider.GetPolicyAsync(
            $"{PermissionPolicyProvider.PermissionPolicyPrefix}Student.Index");

        Assert.NotNull(policy);
        var requirement = Assert.IsType<PermissionRequirement>(
            Assert.Single(policy.Requirements.OfType<PermissionRequirement>()));
        Assert.Contains(
            policy.Requirements,
            item => item is DenyAnonymousAuthorizationRequirement);
        Assert.Equal("Student.Index", requirement.PermissionKey);
    }

    private static IEnumerable<(Type Controller, MethodInfo Method)> GetControllerActions()
    {
        var controllerTypes = typeof(HomeController).Assembly
            .GetTypes()
            .Where(type =>
                type.IsClass &&
                !type.IsAbstract &&
                typeof(Controller).IsAssignableFrom(type));

        foreach (var controller in controllerTypes)
        {
            var actions = controller.GetMethods(
                BindingFlags.Instance | BindingFlags.Public | BindingFlags.DeclaredOnly);
            foreach (var method in actions.Where(IsMvcAction))
            {
                yield return (controller, method);
            }
        }
    }

    private static bool IsMvcAction(MethodInfo method) =>
        method.ReturnType == typeof(IActionResult) ||
        method.ReturnType == typeof(Task<IActionResult>);
}
