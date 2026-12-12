using System.Threading.RateLimiting;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.IdentityModel.JsonWebTokens;

namespace TradeStation.Api.Hosting;

/// <summary>
/// Per-IP limits on credential endpoints and a global per-user/IP ceiling. In-memory per instance:
/// with several API replicas, put a shared limiter (gateway or Redis-backed) in front. See known limitations.
/// </summary>
internal static class RateLimits
{
    public const string Auth = "auth";
    public const string LicencePublic = "licence-public";

    public static IServiceCollection AddTradeStationRateLimits(this IServiceCollection services, IConfiguration configuration)
    {
        var authPerMinute = configuration.GetValue("RateLimiting:AuthPermitPerMinute", 10);
        var licencePerMinute = configuration.GetValue("RateLimiting:LicencePermitPerMinute", 30);
        var globalPerMinute = configuration.GetValue("RateLimiting:GlobalPermitPerMinute", 600);

        services.AddRateLimiter(o =>
        {
            o.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
            o.OnRejected = async (context, ct) =>
            {
                if (context.Lease.TryGetMetadata(MetadataName.RetryAfter, out var retry))
                {
                    context.HttpContext.Response.Headers.RetryAfter = ((int)Math.Ceiling(retry.TotalSeconds)).ToString(System.Globalization.CultureInfo.InvariantCulture);
                }

                await Errors.WriteAsync(context.HttpContext, 429, "RATE_LIMITED", "Too many requests. Please wait and try again.");
            };
            o.AddPolicy(Auth, ctx => Fixed("auth:" + ClientIp(ctx), authPerMinute));
            o.AddPolicy(LicencePublic, ctx => Fixed("lic:" + ClientIp(ctx), licencePerMinute));
            o.GlobalLimiter = PartitionedRateLimiter.Create<HttpContext, string>(ctx =>
            {
                var sub = ctx.User.FindFirst(JwtRegisteredClaimNames.Sub)?.Value;
                return ctx.Request.Path.StartsWithSegments("/health", StringComparison.Ordinal)
                    ? RateLimitPartition.GetNoLimiter("health")
                    : Fixed(sub is null ? "ip:" + ClientIp(ctx) : "user:" + sub, globalPerMinute);
            });
        });
        return services;
    }

    private static RateLimitPartition<string> Fixed(string key, int permits) =>
        RateLimitPartition.GetFixedWindowLimiter(key, _ => new FixedWindowRateLimiterOptions
        {
            PermitLimit = permits,
            Window = TimeSpan.FromMinutes(1),
            QueueLimit = 0,
            AutoReplenishment = true,
        });

    private static string ClientIp(HttpContext ctx) => ctx.Connection.RemoteIpAddress?.ToString() ?? "unknown";
}
