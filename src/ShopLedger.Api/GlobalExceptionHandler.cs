using FluentValidation;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.EntityFrameworkCore;
using ShopLedger.Domain;

namespace ShopLedger.Api;

public sealed class GlobalExceptionHandler : IExceptionHandler
{
    private readonly ILogger<GlobalExceptionHandler> _logger;

    public GlobalExceptionHandler(ILogger<GlobalExceptionHandler> logger) => _logger = logger;

    public async ValueTask<bool> TryHandleAsync(HttpContext context, Exception exception, CancellationToken ct)
    {
        var (status, title, detail, errors) = exception switch
        {
            AppException app => (app.StatusCode, app.Title, app.Message, (IDictionary<string, string[]>?)null),
            ValidationException validation => (StatusCodes.Status400BadRequest, "Validation failed", "One or more fields are invalid.", ToErrors(validation)),
            DbUpdateConcurrencyException => (StatusCodes.Status409Conflict, "Concurrency conflict",
                "The record changed since you read it. Reload it and try again.", null),
            BadHttpRequestException bad => (bad.StatusCode, "Bad request", bad.Message, null),
            _ => (StatusCodes.Status500InternalServerError, "Unexpected error", "The request could not be completed.", null)
        };

        if (status >= 500)
        {
            _logger.LogError(exception, "Unhandled exception for {Method} {Path}", context.Request.Method, context.Request.Path);
        }

        context.Response.StatusCode = status;
        context.Response.ContentType = "application/problem+json";

        var problem = new Dictionary<string, object?>
        {
            ["type"] = $"https://httpstatuses.io/{status}",
            ["title"] = title,
            ["status"] = status,
            ["detail"] = detail,
            ["traceId"] = context.TraceIdentifier
        };

        if (errors is not null)
        {
            problem["errors"] = errors;
        }

        await context.Response.WriteAsJsonAsync(problem, ct);
        return true;
    }

    private static Dictionary<string, string[]> ToErrors(ValidationException exception)
        => exception.Errors
            .GroupBy(e => e.PropertyName)
            .ToDictionary(g => g.Key, g => g.Select(e => e.ErrorMessage).ToArray());
}
