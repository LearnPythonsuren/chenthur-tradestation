using System.Text.Json;
using FluentValidation;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.EntityFrameworkCore;
using TradeStation.Application.Common;
using TradeStation.Contracts.Common;
using TradeStation.Domain.Common;

namespace TradeStation.Api.Hosting;

internal static class Errors
{
    public static Task WriteAsync(HttpContext context, int status, string code, string message, IReadOnlyDictionary<string, string[]>? details = null)
    {
        context.Response.StatusCode = status;
        context.Response.ContentType = "application/json";
        return context.Response.WriteAsJsonAsync(new ErrorEnvelope(new ErrorBody(code, message, context.TraceIdentifier, details)));
    }

    public static IResult Result(HttpContext context, int status, string code, string message, IReadOnlyDictionary<string, string[]>? details = null) =>
        Results.Json(new ErrorEnvelope(new ErrorBody(code, message, context.TraceIdentifier, details)), statusCode: status);

    /// <summary>Maps exceptions to the error envelope. Unexpected errors never leak internals.</summary>
    public static void UseErrorEnvelope(this WebApplication app)
    {
        app.UseExceptionHandler(handler => handler.Run(async context =>
        {
            var ex = context.Features.Get<IExceptionHandlerFeature>()?.Error;
            var logger = context.RequestServices.GetRequiredService<ILoggerFactory>().CreateLogger("TradeStation.Api.Errors");
            switch (ex)
            {
                case AppException app:
                    if (app.RetryAfter is { } retry)
                    {
                        context.Response.Headers.RetryAfter = ((int)Math.Ceiling(Math.Max(1, retry.TotalSeconds))).ToString(System.Globalization.CultureInfo.InvariantCulture);
                    }

                    await WriteAsync(context, app.StatusCode, app.Code, app.Message, app.Details);
                    break;
                case DomainException domain:
                    await WriteAsync(context, StatusCodes.Status400BadRequest, domain.Code, domain.Message);
                    break;
                case ValidationException validation:
                    await WriteAsync(context, 400, "VALIDATION_FAILED", "The request is invalid.", ToDetails(validation));
                    break;
                case DbUpdateConcurrencyException:
                    await WriteAsync(context, 409, "CONCURRENT_UPDATE", "The resource was changed by another request. Please retry.");
                    break;
                case BadHttpRequestException bad:
                    await WriteAsync(context, bad.StatusCode, "REQUEST_INVALID", "The request could not be read.");
                    break;
                case JsonException:
                    await WriteAsync(context, 400, "REQUEST_INVALID", "The request body is not valid JSON.");
                    break;
                default:
                    logger.LogError(ex, "Unhandled exception");
                    await WriteAsync(context, 500, "INTERNAL_ERROR", "An unexpected error occurred.");
                    break;
            }
        }));

        // Framework-generated empty responses (404 unknown route, 405, 415, 401/403 from policies) get the envelope too.
        app.UseStatusCodePages(async ctx =>
        {
            var http = ctx.HttpContext;
            if (http.Response.HasStarted || http.Response.ContentLength > 0 || !string.IsNullOrEmpty(http.Response.ContentType))
            {
                return;
            }

            var (code, message) = http.Response.StatusCode switch
            {
                // Minimal APIs answer an unreadable body (malformed JSON, missing body) with an empty 400.
                400 => ("REQUEST_INVALID", "The request could not be read. Send a valid JSON body."),
                401 => ("AUTH_REQUIRED", "Authentication is required."),
                403 => ("FORBIDDEN", "You do not have permission to perform this action."),
                404 => ("NOT_FOUND", "The resource was not found."),
                405 => ("METHOD_NOT_ALLOWED", "The method is not allowed for this resource."),
                415 => ("UNSUPPORTED_MEDIA_TYPE", "Send the request body as application/json."),
                _ => ("HTTP_" + http.Response.StatusCode, "The request failed."),
            };
            await WriteAsync(http, http.Response.StatusCode, code, message);
        });
    }

    public static IReadOnlyDictionary<string, string[]> ToDetails(ValidationException ex) =>
        ex.Errors.GroupBy(e => JsonNamingPolicy.CamelCase.ConvertName(e.PropertyName))
            .ToDictionary(g => g.Key, g => g.Select(e => e.ErrorMessage).Distinct().ToArray());
}
