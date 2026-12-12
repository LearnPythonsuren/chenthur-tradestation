using System.Text;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.SignalR;
using Microsoft.IdentityModel.Tokens;
using TradeStation.ServiceDefaults;

// Realtime fan-out service. Phase 1 ships the authenticated, tenant-scoped hub skeleton only;
// market-data subscriptions, quotas, gap detection and the Redis backplane arrive in Phase 3.
var builder = WebApplication.CreateBuilder(args);
builder.AddServiceDefaults("tradestation-realtime");

var issuer = builder.Configuration["Jwt:Issuer"] ?? "chenthur-tradestation";
var audience = builder.Configuration["Jwt:Audience"] ?? "chenthur-tradestation-api";
var signingKey = builder.Configuration["Jwt:SigningKey"] ?? string.Empty;
if (Encoding.UTF8.GetByteCount(signingKey) < 32)
{
    throw new InvalidOperationException("Jwt:SigningKey must be at least 32 bytes.");
}

builder.Services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme).AddJwtBearer(o =>
{
    o.MapInboundClaims = false;
    o.TokenValidationParameters = new TokenValidationParameters
    {
        ValidIssuer = issuer,
        ValidAudience = audience,
        IssuerSigningKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(signingKey)),
        ValidAlgorithms = [SecurityAlgorithms.HmacSha256],
        ValidTypes = ["at+jwt"],
        NameClaimType = "sub",
        ClockSkew = TimeSpan.FromSeconds(30),
    };
    o.Events = new JwtBearerEvents
    {
        // Browsers cannot set headers on WebSocket upgrades; accept the token from the query string for the hub path only.
        OnMessageReceived = ctx =>
        {
            if (ctx.HttpContext.Request.Path.StartsWithSegments("/hubs", StringComparison.Ordinal)
                && ctx.Request.Query.TryGetValue("access_token", out var token))
            {
                ctx.Token = token;
            }

            return Task.CompletedTask;
        },
    };
});
builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddAuthorizationBuilder()
    .AddPolicy("tenant-member", p => p.RequireAuthenticatedUser().RequireClaim("tid"));
builder.Services.AddSignalR(o =>
{
    o.MaximumReceiveMessageSize = 32 * 1024;
    o.KeepAliveInterval = TimeSpan.FromSeconds(15);
    o.ClientTimeoutInterval = TimeSpan.FromSeconds(45);
});

var redis = builder.Configuration["Redis:ConnectionString"];
if (!string.IsNullOrWhiteSpace(redis))
{
    builder.Services.AddHealthChecks().AddRedis(redis, "redis", tags: [ServiceDefaultsExtensions.ReadyTag]);
}

var app = builder.Build();
app.UseServiceDefaults();
app.UseAuthentication();
app.UseAuthorization();
app.MapServiceHealth();
app.MapHub<MarketHub>("/hubs/market").RequireAuthorization("tenant-member");
await app.RunAsync();

/// <summary>
/// Each connection joins only its own tenant's group, derived from the validated token. A client can
/// never name a tenant, so feeds cannot cross tenants. Subscriptions are added in Phase 3.
/// </summary>
[Authorize(Policy = "tenant-member")]
internal sealed class MarketHub(TimeProvider clock) : Hub
{
    public static string TenantGroup(string tenantId) => $"tenant:{tenantId}";

    public override async Task OnConnectedAsync()
    {
        var tenantId = Context.User?.FindFirst("tid")?.Value;
        if (string.IsNullOrEmpty(tenantId))
        {
            Context.Abort();
            return;
        }

        await Groups.AddToGroupAsync(Context.ConnectionId, TenantGroup(tenantId));
        await base.OnConnectedAsync();
    }

    /// <summary>Heartbeat: lets clients measure round-trip latency and confirm authorization.</summary>
    public object Ping() => new { serverTimeUtc = clock.GetUtcNow(), status = "skeleton", plannedPhase = "Phase 3" };
}
