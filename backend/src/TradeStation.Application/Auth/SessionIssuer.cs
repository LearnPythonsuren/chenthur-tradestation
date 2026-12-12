using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using TradeStation.Application.Abstractions;
using TradeStation.Application.Common;
using TradeStation.Application.Security;
using TradeStation.Domain.Audit;
using TradeStation.Domain.Identity;
using TradeStation.Domain.Tenancy;

namespace TradeStation.Application.Auth;

/// <summary>Creates a session (refresh-token family) and the first access token for it.</summary>
public sealed class SessionIssuer(
    IAppDbContext db,
    ITokenIssuer tokens,
    ISecureHasher hasher,
    IAuditLog audit,
    IEmailSender email,
    IRequestContext ctx,
    TimeProvider clock,
    IOptions<AuthOptions> options,
    ILogger<SessionIssuer> logger)
{
    public async Task<SessionTokens> StartSessionAsync(
        User user,
        TenantUser membership,
        DeviceInfo device,
        IReadOnlyList<string> authMethods,
        CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        var deviceId = string.IsNullOrWhiteSpace(device.DeviceId) ? SecureTokens.NewUrlToken(16) : device.DeviceId.Trim();
        var deviceName = Truncate(device.DeviceName, 100);
        var userAgent = Truncate(ctx.UserAgent, 300);

        // New-device detection needs a stable client-supplied device id; without one every sign-in would look new.
        var isNewDevice = false;
        if (!string.IsNullOrWhiteSpace(device.DeviceId))
        {
            var priorDevices = await db.RefreshTokens.Where(t => t.UserId == user.Id).Select(t => t.DeviceId).Distinct().ToListAsync(ct);
            isNewDevice = priorDevices.Count > 0 && !priorDevices.Contains(deviceId);
        }

        var raw = SecureTokens.NewUrlToken();
        var familyId = Guid.NewGuid();
        var refresh = new RefreshToken(
            Guid.NewGuid(),
            user.Id,
            membership.TenantId,
            familyId,
            hasher.HashToken(raw),
            deviceId,
            deviceName,
            userAgent,
            ctx.IpAddress is null ? null : hasher.KeyedHash("ip", ctx.IpAddress),
            string.Join(' ', authMethods),
            now,
            now,
            TimeSpan.FromDays(options.Value.RefreshTokenDays));
        db.RefreshTokens.Add(refresh);

        user.RegisterSuccessfulSignIn(now);
        audit.Record(
            AuditActions.LoginSucceeded,
            "user",
            user.Id.ToString(),
            new Dictionary<string, string?> { ["sessionId"] = familyId.ToString(), ["amr"] = refresh.AuthMethods },
            membership.TenantId,
            user.Id);
        if (isNewDevice)
        {
            audit.Record(
                AuditActions.LoginNewDevice,
                "user",
                user.Id.ToString(),
                new Dictionary<string, string?> { ["sessionId"] = familyId.ToString(), ["deviceName"] = deviceName },
                membership.TenantId,
                user.Id);
        }

        await db.SaveChangesAsync(ct);

        if (isNewDevice && options.Value.NotifyOnNewDevice)
        {
            await TrySendAsync(EmailTemplates.NewDeviceSignIn(user.Email, user.DisplayName, deviceName ?? userAgent ?? "unknown device", now), ct);
        }

        var access = tokens.IssueAccessToken(new AccessTokenClaims(
            user.Id, membership.TenantId, membership.Role, user.PlatformRole, familyId, authMethods));
        return new SessionTokens(access.Token, access.ExpiresAt, raw, refresh.ExpiresAt, familyId);
    }

    public async Task TrySendAsync(EmailMessage message, CancellationToken ct)
    {
        try
        {
            await email.SendAsync(message, ct);
        }
        catch (Exception ex)
        {
            // Never fail an auth flow (or reveal account state) because mail delivery failed.
            logger.LogWarning(ex, "E-mail delivery failed for template {Subject}", message.Subject);
        }
    }

    private static string? Truncate(string? value, int max) =>
        string.IsNullOrWhiteSpace(value) ? null : value.Trim().Length <= max ? value.Trim() : value.Trim()[..max];
}
