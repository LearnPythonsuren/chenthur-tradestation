using TradeStation.Application.Common;
using TradeStation.Domain.Identity;
using TradeStation.Domain.Tenancy;

namespace TradeStation.Application.Abstractions;

/// <summary>Who is calling and from where. Populated from the validated access token.</summary>
public interface IRequestContext
{
    Guid? UserId { get; }

    Guid? TenantId { get; }

    TenantRole? TenantRole { get; }

    PlatformRole PlatformRole { get; }

    /// <summary>Refresh-token family id (one signed-in session).</summary>
    Guid? SessionId { get; }

    IReadOnlyList<string> AuthMethods { get; }

    string CorrelationId { get; }

    string? IpAddress { get; }

    string? UserAgent { get; }
}

public static class RequestContextExtensions
{
    public static Guid RequireUserId(this IRequestContext ctx) =>
        ctx.UserId ?? throw AppException.Unauthorized("AUTH_REQUIRED", "Authentication is required.");

    public static Guid RequireTenantId(this IRequestContext ctx) =>
        ctx.TenantId ?? throw AppException.Unauthorized("AUTH_REQUIRED", "Authentication is required.");

    public static void RequireTenantPermission(this IRequestContext ctx, Func<TenantRole, bool> permission)
    {
        if (ctx.TenantRole is not { } role || !permission(role))
        {
            throw AppException.Forbidden("FORBIDDEN", "You do not have permission to perform this action.");
        }
    }

    public static bool HasMfa(this IRequestContext ctx) => ctx.AuthMethods.Contains("mfa");
}
