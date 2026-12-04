using System.Security.Claims;
using DemoMVC.Services.Authorization;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Abstractions;
using Microsoft.AspNetCore.Mvc.ModelBinding;
using Microsoft.AspNetCore.Mvc.Razor;
using Microsoft.AspNetCore.Mvc.Rendering;
using Microsoft.AspNetCore.Mvc.ViewFeatures;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;

namespace DemoMVC.Tests.Infrastructure;

public static class RazorViewRenderer
{
    public static async Task<string> RenderAsync<TModel>(
        IServiceProvider services,
        string controller,
        string viewPath,
        TModel model,
        string role,
        Action<ViewDataDictionary<TModel>>? configureViewData = null)
    {
        var claims = new[]
        {
            new Claim(ClaimTypes.NameIdentifier, "view-test-user"),
            new Claim(ClaimTypes.Name, "view-test-user"),
            new Claim(ClaimTypes.Role, role)
        };
        var identity = new ClaimsIdentity(
            claims,
            "ViewTest",
            ClaimTypes.Name,
            ClaimTypes.Role);
        var httpContext = new DefaultHttpContext
        {
            RequestServices = new AuthorizationServiceProvider(
                services,
                new RoleViewAuthorizationService(role)),
            User = new ClaimsPrincipal(identity)
        };
        httpContext.Request.Scheme = "https";
        httpContext.Request.Host = new HostString("localhost");

        var routeData = new RouteData();
        routeData.Values["controller"] = controller;
        routeData.Values["action"] = "Index";
        routeData.Routers.Add(TestRouter.Instance);

        var actionContext = new ActionContext(
            httpContext,
            routeData,
            new ActionDescriptor
            {
                RouteValues = new Dictionary<string, string?>
                {
                    ["controller"] = controller,
                    ["action"] = "Index"
                }
            });
        var viewEngine = services.GetRequiredService<IRazorViewEngine>();
        var viewResult = viewEngine.GetView(
            executingFilePath: null,
            viewPath,
            isMainPage: true);
        if (!viewResult.Success)
        {
            throw new InvalidOperationException(
                $"Could not locate Razor view '{viewPath}'.");
        }

        var metadataProvider =
            services.GetRequiredService<IModelMetadataProvider>();
        var viewData = new ViewDataDictionary<TModel>(
            metadataProvider,
            new ModelStateDictionary())
        {
            Model = model
        };
        configureViewData?.Invoke(viewData);

        var tempData = new TempDataDictionary(
            httpContext,
            services.GetRequiredService<ITempDataProvider>());
        using var writer = new StringWriter();
        var viewContext = new ViewContext(
            actionContext,
            viewResult.View,
            viewData,
            tempData,
            writer,
            new HtmlHelperOptions());

        await viewResult.View.RenderAsync(viewContext);
        return writer.ToString();
    }

    private sealed class TestRouter : IRouter
    {
        public static TestRouter Instance { get; } = new();

        public Task RouteAsync(RouteContext context)
        {
            return Task.CompletedTask;
        }

        public VirtualPathData? GetVirtualPath(VirtualPathContext context)
        {
            var controller = context.Values.TryGetValue("controller", out var value)
                ? value
                : context.AmbientValues["controller"];
            var action = context.Values.TryGetValue("action", out value)
                ? value
                : context.AmbientValues["action"];

            if (controller is null || action is null)
            {
                return null;
            }

            return new VirtualPathData(
                this,
                $"/{controller}/{action}");
        }

    }

    private sealed class AuthorizationServiceProvider(
        IServiceProvider fallback,
        IAuthorizationService authorizationService) : IServiceProvider
    {
        public object? GetService(Type serviceType) =>
            serviceType == typeof(IAuthorizationService)
                ? authorizationService
                : fallback.GetService(serviceType);
    }

    private sealed class RoleViewAuthorizationService(string role)
        : IAuthorizationService
    {
        public Task<AuthorizationResult> AuthorizeAsync(
            ClaimsPrincipal user,
            object? resource,
            IEnumerable<IAuthorizationRequirement> requirements) =>
            Task.FromResult(AuthorizationResult.Failed());

        public Task<AuthorizationResult> AuthorizeAsync(
            ClaimsPrincipal user,
            object? resource,
            string policyName)
        {
            var permissionKey = policyName.StartsWith(
                PermissionPolicyProvider.PermissionPolicyPrefix,
                StringComparison.Ordinal)
                ? policyName[PermissionPolicyProvider.PermissionPolicyPrefix.Length..]
                : string.Empty;
            var canAccess = policyName == PermissionPolicyProvider.AdminPolicy
                ? role == "Admin"
                : role is "Admin" or "Manager" ||
                role == "User" &&
                (permissionKey.EndsWith(".Index", StringComparison.Ordinal) ||
                 permissionKey.EndsWith(".Details", StringComparison.Ordinal));

            return Task.FromResult(
                canAccess ? AuthorizationResult.Success() : AuthorizationResult.Failed());
        }
    }
}
