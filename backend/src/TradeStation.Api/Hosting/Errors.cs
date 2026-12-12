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

    /// <summary>
    /// Writes the envelope for exceptions that represent an expected client error (4xx). Returns false
    /// for anything else, which must be treated as an unexpected server error.
    /// </summary>
    private static async Task<bool> TryWriteExpectedAsync(HttpContext context, Exception ex)
    {
        switch (ex)
        {
            case AppException app:
                if (app.RetryAfter is { } retry)
                {
                    context.Response.Headers.RetryAfter = ((int)Math.Ceiling(Math.Max(1, retry.TotalSeconds))).ToString(System.Globalization.CultureInfo.InvariantCulture);
                }

                await WriteAsync(context, app.StatusCode, app.Code, app.Message, app.Details);
                return true;
            case DomainException domain:
                await WriteAsync(context, StatusCodes.Status400BadRequest, domain.Code, domain.Message);
                return true;
            case ValidationException validation:
                await WriteAsync(context, 400, "VALIDATION_FAILED", "The request is invalid.", ToDetails(validation));
                return true;
            case DbUpdateConcurrencyException:
                await WriteAsync(context, 409, "CONCURRENT_UPDATE", "The resource was changed by another request. Please retry.");
                return true;
            case BadHttpRequestException bad:
                await WriteAsync(context, bad.StatusCode, "REQUEST_INVALID", "The request could not be read.");
                return true;
            case JsonException:
                await WriteAsync(context, 400, "REQUEST_INVALID", "The request body is not valid JSON.");
                return true;
            default:
                return false;
        }
    }

    /// <summary>Maps exceptions to the error envelope. Unexpected errors never leak internals.</summary>
    public static void UseErrorEnvelope(this WebApplication app)
    {
        // Unexpected exceptions: logged as errors with the stack trace, answered with a generic 500.
        app.UseExceptionHandler(handler => handler.Run(async context =>
        {
            var ex = context.Features.Get<IExceptionHandlerFeature>()?.Error;
            if (ex is null || !await TryWriteExpectedAsync(context, ex))
            {
                await WriteAsync(context, 500, "INTERNAL_ERROR", "An unexpected error occurred.");
            }
        }));

        // Expected client errors (bad input, failed sign-in, missing entitlement...) are part of normal
        // operation: answer them here so the exception handler above does not log them as server errors.
        // Security-relevant outcomes are recorded in the audit log by the services themselves.
        app.Use(async (context, next) =>
        {
            try
            {
                await next(context);
            }
            catch (Exception ex) when (!context.Response.HasStarted && IsExpected(ex))
            {
                context.RequestServices.GetRequiredService<ILoggerFactory>().CreateLogger("TradeStation.Api.Errors")
                    .LogDebug("Request failed with an expected error: {ErrorType}", ex.GetType().Name);
                await TryWriteExpectedAsync(context, ex);
            }
        });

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

    private static bool IsExpected(Exception ex) =>
        ex is AppException or DomainException or ValidationException or DbUpdateConcurrencyException or BadHttpRequestException or JsonException;

    public static IReadOnlyDictionary<string, string[]> ToDetails(ValidationException ex) =>
        ex.Errors.GroupBy(e => JsonNamingPolicy.CamelCase.ConvertName(e.PropertyName))
            .ToDictionary(g => g.Key, g => g.Select(e => e.ErrorMessage).Distinct().ToArray());
}
