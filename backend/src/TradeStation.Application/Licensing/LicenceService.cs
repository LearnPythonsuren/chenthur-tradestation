using System.Security.Cryptography;
using System.Text;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using TradeStation.Application.Abstractions;
using TradeStation.Application.Common;
using TradeStation.Application.Security;
using TradeStation.Contracts.Licensing;
using TradeStation.Domain.Audit;
using TradeStation.Domain.Common;
using TradeStation.Domain.Licensing;
using TradeStation.Domain.Tenancy;

namespace TradeStation.Application.Licensing;

public sealed class LicenceService(
    IAppDbContext db,
    IEntitlementService entitlements,
    ILicenceTokenService licenceTokens,
    ISecureHasher hasher,
    IAuditLog audit,
    IRequestContext ctx,
    TimeProvider clock,
    IOptions<LicensingOptions> options)
{
    public const string EntitlementNotice =
        "Software entitlements only. They do not grant market-data subscriptions or broker permissions, " +
        "which you contract directly with each provider.";

    public async Task<LicenceDto> GetCurrentAsync(CancellationToken ct)
    {
        var licence = await LoadCurrentAsync(ct) ?? throw AppException.NotFound("LICENCE_NONE", "This workspace has no licence.");
        return licence.ToDto(clock.GetUtcNow());
    }

    public async Task<IReadOnlyList<LicenceDto>> ListAsync(CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        var licences = await db.Licences.Include(l => l.Plan).Include(l => l.Activations).OrderByDescending(l => l.CreatedAt).ToListAsync(ct);
        await PersistStatusTransitionsAsync(licences, now, ct);
        return licences.Select(l => l.ToDto(now)).ToList();
    }

    public async Task<EntitlementsDto> GetEntitlementsAsync(CancellationToken ct)
    {
        var e = await entitlements.GetAsync(ctx.RequireTenantId(), ct);
        return new EntitlementsDto(e.Status?.ToString() ?? "None", e.PlanCode, e.Features, e.Limits, EntitlementNotice);
    }

    public async Task<IReadOnlyList<DeviceDto>> ListDevicesAsync(CancellationToken ct)
    {
        var licence = await LoadCurrentAsync(ct);
        return licence is null
            ? []
            : licence.Activations.OrderByDescending(a => a.IsActive).ThenByDescending(a => a.LastSeenAt).Select(a => a.ToDto()).ToList();
    }

    public async Task<ActivateDeviceResponse> ActivateDeviceAsync(ActivateDeviceRequest request, CancellationToken ct)
    {
        ctx.RequireTenantPermission(TenantPermissions.CanManageLicenceDevices);
        var now = clock.GetUtcNow();
        Licence? licence;
        if (!string.IsNullOrWhiteSpace(request.LicenceKey))
        {
            var keyHash = hasher.HashToken(SecureTokens.NormalizeLicenceKey(request.LicenceKey));
            // Tenant query filter applies: a key belonging to another tenant is simply not found.
            licence = await db.Licences.Include(l => l.Plan).Include(l => l.Activations).SingleOrDefaultAsync(l => l.LicenceKeyHash == keyHash, ct);
        }
        else
        {
            licence = await LoadCurrentAsync(ct);
        }

        if (licence is null)
        {
            throw AppException.NotFound("LICENCE_NOT_FOUND", "Licence not found for this workspace.");
        }

        LicenceActivation activation;
        try
        {
            activation = licence.ActivateDevice(Guid.NewGuid(), FingerprintHash(request.DeviceFingerprint), request.DeviceName, now);
        }
        catch (DomainException ex) when (ex.Code == "LICENCE_DEVICE_LIMIT")
        {
            audit.Record(AuditActions.LicenceDeviceLimitReached, "licence", licence.Id.ToString());
            await db.SaveChangesAsync(ct);
            throw AppException.Conflict(ex.Code, ex.Message);
        }
        catch (DomainException ex) when (ex.Code == "LICENCE_NOT_ACTIVE")
        {
            // Same status as the heartbeat: the licence does not currently grant access.
            throw AppException.Forbidden(ex.Code, ex.Message);
        }
        catch (DomainException ex)
        {
            throw AppException.Conflict(ex.Code, ex.Message);
        }

        audit.Record(
            AuditActions.LicenceDeviceActivated,
            "licence",
            licence.Id.ToString(),
            new Dictionary<string, string?> { ["activationId"] = activation.Id.ToString(), ["deviceName"] = activation.DeviceName });
        await SaveWithConcurrencyGuardAsync(ct);

        var (token, until) = IssueToken(licence, activation, request.DeviceFingerprint, now);
        return new ActivateDeviceResponse(activation.ToDto(), token, until);
    }

    public async Task DeactivateDeviceAsync(Guid activationId, CancellationToken ct)
    {
        ctx.RequireTenantPermission(TenantPermissions.CanManageLicenceDevices);
        var now = clock.GetUtcNow();
        var licence = await db.Licences.Include(l => l.Activations)
            .SingleOrDefaultAsync(l => l.Activations.Any(a => a.Id == activationId), ct)
            ?? throw AppException.NotFound("LICENCE_DEVICE_NOT_FOUND", "Device activation not found.");
        try
        {
            licence.DeactivateDevice(activationId, now);
        }
        catch (DomainException ex)
        {
            throw AppException.NotFound(ex.Code, ex.Message);
        }

        audit.Record(
            AuditActions.LicenceDeviceDeactivated,
            "licence",
            licence.Id.ToString(),
            new Dictionary<string, string?> { ["activationId"] = activationId.ToString() });
        await SaveWithConcurrencyGuardAsync(ct);
    }

    /// <summary>
    /// Periodic validation for local/hybrid installations. Authenticated by possession of a previously
    /// issued, correctly signed licence token plus the device fingerprint it was issued to.
    /// </summary>
    public async Task<LicenceHeartbeatResponse> HeartbeatAsync(LicenceHeartbeatRequest request, CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        var claims = licenceTokens.Validate(request.LicenceToken, requireUnexpired: false, now)
            ?? throw AppException.Unauthorized("LICENCE_TOKEN_INVALID", "The licence token is not valid.");
        if (!FixedTimeEquals(Sha256Hex(request.DeviceFingerprint), claims.DeviceFingerprintSha256))
        {
            throw AppException.Unauthorized("LICENCE_TOKEN_INVALID", "The licence token is not valid.");
        }

        // Anonymous, token-authenticated path: no tenant context, so the filter is bypassed and the
        // query is pinned to the tenant and licence named in the verified token.
        var licence = await db.Licences.IgnoreQueryFilters()
            .Include(l => l.Plan)
            .Include(l => l.Activations)
            .SingleOrDefaultAsync(l => l.Id == claims.LicenceId && l.TenantId == claims.TenantId, ct)
            ?? throw AppException.Unauthorized("LICENCE_TOKEN_INVALID", "The licence token is not valid.");
        var activation = licence.Activations.SingleOrDefault(a => a.Id == claims.ActivationId);
        if (activation is null || !activation.IsActive || activation.DeviceFingerprintHash != FingerprintHash(request.DeviceFingerprint))
        {
            throw AppException.Forbidden("LICENCE_DEVICE_DEACTIVATED", "This device is no longer activated for the licence.");
        }

        if (licence.RefreshStatus(now) is { } previous)
        {
            RecordStatusChange(licence, previous);
        }

        if (!licence.GrantsAccess(now))
        {
            await db.SaveChangesAsync(ct);
            throw AppException.Forbidden("LICENCE_NOT_ACTIVE", $"The licence is {licence.Status}.");
        }

        activation.Seen(now);
        await db.SaveChangesAsync(ct);
        var (token, until) = IssueToken(licence, activation, request.DeviceFingerprint, now);
        return new LicenceHeartbeatResponse(token, until, licence.Status.ToString());
    }

    public JsonWebKeySetDto GetPublicKeys() => new(licenceTokens.PublicKeys);

    private async Task<Licence?> LoadCurrentAsync(CancellationToken ct)
    {
        ctx.RequireTenantId();
        var now = clock.GetUtcNow();
        var licences = await db.Licences.Include(l => l.Plan).Include(l => l.Activations).ToListAsync(ct);
        await PersistStatusTransitionsAsync(licences, now, ct);
        return CurrentLicenceSelector.Select(licences, now);
    }

    private async Task PersistStatusTransitionsAsync(IEnumerable<Licence> licences, DateTimeOffset now, CancellationToken ct)
    {
        var changed = false;
        foreach (var l in licences)
        {
            if (l.RefreshStatus(now) is { } previous)
            {
                RecordStatusChange(l, previous);
                changed = true;
            }
        }

        if (changed)
        {
            await SaveWithConcurrencyGuardAsync(ct);
        }
    }

    private void RecordStatusChange(Licence licence, LicenceStatus previous) =>
        audit.Record(
            AuditActions.LicenceStatusChanged,
            "licence",
            licence.Id.ToString(),
            new Dictionary<string, string?> { ["from"] = previous.ToString(), ["to"] = licence.Status.ToString() },
            tenantId: licence.TenantId,
            actorUserId: null);

    private (string Token, DateTimeOffset OfflineValidUntil) IssueToken(Licence licence, LicenceActivation activation, string fingerprint, DateTimeOffset now)
    {
        var until = now.AddDays(options.Value.OfflineGraceDays);
        if (licence.GraceUntil is { } grace && grace < until)
        {
            until = grace;
        }

        var plan = licence.Plan!;
        var limits = new Dictionary<string, long>(plan.Limits) { [LimitKeys.MaxDevices] = licence.MaxDevices };
        var token = licenceTokens.Issue(new LicenceTokenClaims(
            licence.Id,
            licence.TenantId,
            activation.Id,
            Sha256Hex(fingerprint),
            plan.Code,
            licence.EvaluateStatus(now).ToString(),
            licence.IsTrial,
            FeatureKeys.All.Where(plan.HasFeature).ToList(),
            limits,
            licence.ExpiresAt,
            licence.GraceUntil,
            now,
            until));
        return (token, until);
    }

    private async Task SaveWithConcurrencyGuardAsync(CancellationToken ct)
    {
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateConcurrencyException)
        {
            throw AppException.Conflict("CONCURRENT_UPDATE", "The licence was changed by another request. Please retry.");
        }
    }

    private string FingerprintHash(string fingerprint) => hasher.KeyedHash("device", fingerprint.Trim());

    private static string Sha256Hex(string value) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(value.Trim()))).ToLowerInvariant();

    private static bool FixedTimeEquals(string a, string b) =>
        CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(a), Encoding.UTF8.GetBytes(b));
}
