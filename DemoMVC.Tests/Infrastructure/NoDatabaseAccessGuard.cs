using System.Data.Common;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace DemoMVC.Tests.Infrastructure;

public sealed class NoDatabaseAccessGuard : DbConnectionInterceptor
{
    public static NoDatabaseAccessGuard Instance { get; } = new();

    public override InterceptionResult ConnectionOpening(
        DbConnection connection,
        ConnectionEventData eventData,
        InterceptionResult result)
    {
        throw new NoDatabaseAccessException();
    }

    public override ValueTask<InterceptionResult> ConnectionOpeningAsync(
        DbConnection connection,
        ConnectionEventData eventData,
        InterceptionResult result,
        CancellationToken cancellationToken = default)
    {
        return ValueTask.FromException<InterceptionResult>(
            new NoDatabaseAccessException());
    }
}

public sealed class NoDatabaseAccessException : InvalidOperationException
{
    public NoDatabaseAccessException()
        : base("Database access is disabled for this test host.")
    {
    }
}

public sealed class DatabaseGuardExceptionFilter : IExceptionFilter
{
    public void OnException(ExceptionContext context)
    {
        if (context.Exception is not NoDatabaseAccessException)
        {
            return;
        }

        context.HttpContext.Response.Headers["X-Test-Database-Guard"] =
            "blocked";
        context.Result = new StatusCodeResult(StatusCodes.Status418ImATeapot);
        context.ExceptionHandled = true;
    }
}
