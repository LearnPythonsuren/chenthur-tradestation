using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.IdentityModel.Tokens;
using Microsoft.OpenApi.Models;
using TradeStation.Api.Cli;
using TradeStation.Api.Endpoints;
using TradeStation.Api.Hosting;
using TradeStation.Application.Abstractions;
using TradeStation.Infrastructure;
using TradeStation.Infrastructure.Persistence;
using TradeStation.Infrastructure.Security;
using TradeStation.ServiceDefaults;

if (args is ["generate-secrets", ..])
{
    Console.Write(CliCommands.GenerateSecrets(compose: args.Contains("--compose")));
    return 0;
}

var builder = WebApplication.CreateBuilder(args);
builder.AddServiceDefaults("tradestation-api");
var config = builder.Configuration;

builder.Services.AddHttpContextAccessor();
builder.Services.AddScoped<IRequestContext, HttpRequestContext>();
builder.Services.AddInfrastructure(config, builder.Environment);

var jwt = config.GetSection(JwtOptions.Section).Get<JwtOptions>() ?? new JwtOptions();
builder.Services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme).AddJwtBearer(o =>
{
    o.MapInboundClaims = false;
    o.TokenValidationParameters = new TokenValidationParameters
    {
        ValidIssuer = jwt.Issuer,
        ValidAudience = jwt.Audience,
        IssuerSigningKey = JwtTokenIssuer.CreateKey(jwt.SigningKey),
        ValidAlgorithms = [SecurityAlgorithms.HmacSha256],
        // Only access tokens: MFA challenge tokens have another type and audience and are rejected here.
        ValidTypes = [JwtOptions.AccessTokenType],
        NameClaimType = "sub",
        RoleClaimType = JwtTokenIssuer.ClaimTenantRole,
        ClockSkew = TimeSpan.FromSeconds(30),
    };
    o.Events = new JwtBearerEvents
    {
        OnChallenge = async ctx =>
        {
            ctx.HandleResponse();
            await Errors.WriteAsync(ctx.HttpContext, 401, "AUTH_REQUIRED", "Authentication is required or the access token has expired.");
        },
        OnForbidden = ctx => Errors.WriteAsync(ctx.HttpContext, 403, "FORBIDDEN", "You do not have permission to perform this action."),
    };
});
// Token lifetime is checked against the application clock (TimeProvider), so every component agrees on "now".
builder.Services.AddOptions<JwtBearerOptions>(JwtBearerDefaults.AuthenticationScheme).Configure<TimeProvider>((o, clock) =>
    o.TokenValidationParameters.LifetimeValidator = (nbf, exp, _, p) =>
    {
        var now = clock.GetUtcNow().UtcDateTime;
        return exp is { } e && e > now - p.ClockSkew && (nbf is null || nbf <= now + p.ClockSkew);
    });
builder.Services.AddTradeStationAuthorization(config);
builder.Services.AddTradeStationRateLimits(config);

var corsOrigins = config.GetSection("Cors:AllowedOrigins").Get<string[]>() ?? [];
builder.Services.AddCors(o => o.AddDefaultPolicy(p =>
{
    if (corsOrigins.Length > 0)
    {
        p.WithOrigins(corsOrigins).AllowAnyHeader().WithMethods("GET", "POST", "PUT", "PATCH", "DELETE").AllowCredentials()
            .WithExposedHeaders(CorrelationIdMiddleware.HeaderName, "Retry-After");
    }
}));

var healthChecks = builder.Services.AddHealthChecks().AddDbContextCheck<AppDbContext>("postgres", tags: [ServiceDefaultsExtensions.ReadyTag]);
if (!string.IsNullOrWhiteSpace(config["Redis:ConnectionString"]))
{
    healthChecks.AddRedis(sp => sp.GetRequiredService<StackExchange.Redis.IConnectionMultiplexer>(), "redis", tags: [ServiceDefaultsExtensions.ReadyTag]);
}

var swaggerEnabled = builder.Environment.IsDevelopment() || config.GetValue("Api:EnableSwagger", false);
if (swaggerEnabled)
{
    builder.Services.AddEndpointsApiExplorer();
    builder.Services.AddSwaggerGen(o =>
    {
        o.SwaggerDoc("v1", new OpenApiInfo { Title = "Chenthur TradeStation API", Version = "v1" });
        o.CustomSchemaIds(t => t.FullName?.Replace("TradeStation.Contracts.", string.Empty, StringComparison.Ordinal).Replace('+', '.'));
        var scheme = new OpenApiSecurityScheme
        {
            Type = SecuritySchemeType.Http,
            Scheme = "bearer",
            BearerFormat = "JWT",
            Reference = new OpenApiReference { Type = ReferenceType.SecurityScheme, Id = "bearer" },
        };
        o.AddSecurityDefinition("bearer", scheme);
        o.AddSecurityRequirement(new OpenApiSecurityRequirement { [scheme] = [] });
    });
}

var app = builder.Build();

if (args.Length > 0 && CliCommands.Names.Contains(args[0]))
{
    return await CliCommands.RunAsync(app, args);
}

// Fail fast on missing or malformed key material instead of at first use.
_ = app.Services.GetRequiredService<ISecretProtector>();
_ = app.Services.GetRequiredService<ISecureHasher>();
_ = app.Services.GetRequiredService<ILicenceTokenService>();

if (config.GetValue("Database:MigrateOnStartup", false))
{
    await using var scope = app.Services.CreateAsyncScope();
    var init = scope.ServiceProvider.GetRequiredService<DatabaseInitializer>();
    await init.MigrateAsync(CancellationToken.None);
    await init.SeedPlansAsync(CancellationToken.None);
    await init.SyncProvidersAsync(CancellationToken.None);
}

app.UseServiceDefaults();
app.UseErrorEnvelope();
if (swaggerEnabled)
{
    app.UseSwagger();
    app.UseSwaggerUI(o => o.SwaggerEndpoint("/swagger/v1/swagger.json", "TradeStation API v1"));
}

app.UseCors();
app.UseAuthentication();
app.UseRateLimiter();
app.UseAuthorization();

app.MapServiceHealth();
var api = app.MapGroup("/api/v1").AddEndpointFilterFactory(ValidationFilter.Factory);
api.MapSystemEndpoints();
api.MapAuthEndpoints();
api.MapTenantEndpoints();
api.MapLicenceEndpoints();
api.MapAdminEndpoints();
api.MapProviderEndpoints();
api.MapMarketEndpoints();

await app.RunAsync();
return 0;

/// <summary>Entry point type, exposed for WebApplicationFactory in tests.</summary>
public partial class Program;
