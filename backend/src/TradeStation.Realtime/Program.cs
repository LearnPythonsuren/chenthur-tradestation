using System.Text;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.IdentityModel.Tokens;
using TradeStation.Application.Abstractions;
using TradeStation.Infrastructure;
using TradeStation.Infrastructure.Persistence;
using TradeStation.Realtime.Market;
using TradeStation.ServiceDefaults;

// Realtime gateway (spec §7.8): authenticated SignalR hub for live quotes and feed health. It reads entitlements
// from the database and quotes from the market bus (Redis in deployments); it never talks to a vendor itself.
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
builder.Services.AddAuthorizationBuilder()
    .AddPolicy(RealtimePolicies.TenantMember, p => p.RequireAuthenticatedUser().RequireClaim(RealtimePolicies.TenantClaim));
builder.Services.AddSignalR(o =>
{
    o.MaximumReceiveMessageSize = 32 * 1024;
    o.KeepAliveInterval = TimeSpan.FromSeconds(15);
    o.ClientTimeoutInterval = TimeSpan.FromSeconds(45);
    o.MaximumParallelInvocationsPerClient = 1;
});

// Database (entitlements, instruments) and the market bus. No user context: the hub passes the tenant from the
// validated token to every query explicitly.
builder.Services.AddScoped<IRequestContext, SystemRequestContext>();
builder.Services.AddInfrastructureCore(builder.Configuration);
builder.Services.Configure<RealtimeOptions>(builder.Configuration.GetSection(RealtimeOptions.Section));
builder.Services.AddSingleton<SubscriptionRegistry>();
builder.Services.AddSingleton<MarketFanout>();
builder.Services.AddHostedService(sp => sp.GetRequiredService<MarketFanout>());

var health = builder.Services.AddHealthChecks().AddDbContextCheck<AppDbContext>("postgres", tags: [ServiceDefaultsExtensions.ReadyTag]);
var redis = builder.Configuration["Redis:ConnectionString"];
if (!string.IsNullOrWhiteSpace(redis))
{
    health.AddRedis(redis, "redis", tags: [ServiceDefaultsExtensions.ReadyTag]);
}

var app = builder.Build();
app.UseServiceDefaults();
app.UseAuthentication();
app.UseAuthorization();
app.MapServiceHealth();
app.MapHub<MarketHub>("/hubs/market").RequireAuthorization(RealtimePolicies.TenantMember);
await app.RunAsync();

namespace TradeStation.Realtime
{
    /// <summary>Marks this assembly for test hosts (WebApplicationFactory).</summary>
    public sealed class RealtimeAssemblyMarker;
}
