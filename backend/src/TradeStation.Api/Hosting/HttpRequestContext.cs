using Microsoft.IdentityModel.JsonWebTokens;
using TradeStation.Application.Abstractions;
using TradeStation.Domain.Identity;
using TradeStation.Domain.Tenancy;
using TradeStation.Infrastructure.Security;

namespace TradeStation.Api.Hosting;

/// <summary>Request context derived only from the validated access token and the connection.</summary>
internal sealed class HttpRequestContext(IHttpContextAccessor accessor) : IRequestContext
{
    private HttpContext? Http => accessor.HttpContext;

    private bool Authenticated => Http?.User.Identity?.IsAuthenticated == true;

    public Guid? UserId => Authenticated ? ReadGuid(JwtRegisteredClaimNames.Sub) : null;

    public Guid? TenantId => Authenticated ? ReadGuid(JwtTokenIssuer.ClaimTenant) : null;

    public TenantRole? TenantRole =>
        Authenticated && Enum.TryParse<TenantRole>(Http!.User.FindFirst(JwtTokenIssuer.ClaimTenantRole)?.Value, out var r) && Enum.IsDefined(r)
            ? r
            : null;

    public PlatformRole PlatformRole =>
        Authenticated && Enum.TryParse<PlatformRole>(Http!.User.FindFirst(JwtTokenIssuer.ClaimPlatformRole)?.Value, out var r) && Enum.IsDefined(r)
            ? r
            : PlatformRole.None;

    public Guid? SessionId => Authenticated ? ReadGuid(JwtTokenIssuer.ClaimSession) : null;

    public IReadOnlyList<string> AuthMethods =>
        Authenticated ? Http!.User.FindAll(JwtTokenIssuer.ClaimAuthMethods).Select(c => c.Value).ToList() : [];

    public string CorrelationId => Http?.TraceIdentifier ?? "none";

    public string? IpAddress => Http?.Connection.RemoteIpAddress?.ToString();

    public string? UserAgent => Http?.Request.Headers.UserAgent.ToString() is { Length: > 0 } ua ? ua : null;

    private Guid? ReadGuid(string claim) => Guid.TryParse(Http?.User.FindFirst(claim)?.Value, out var g) ? g : null;
}
