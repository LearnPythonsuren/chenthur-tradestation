using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using TradeStation.Application.Abstractions;
using TradeStation.Application.Common;
using TradeStation.Application.Licensing;
using TradeStation.Contracts.MarketData;
using TradeStation.Domain.Audit;
using TradeStation.Domain.Common;
using TradeStation.Domain.Licensing;
using TradeStation.Domain.MarketData;
using TradeStation.Domain.Tenancy;

namespace TradeStation.Application.MarketData;

/// <summary>
/// Use cases for a tenant's market-data provider connections (spec §3.3, §7.3). The API never holds a
/// long-lived provider session: connect and disconnect record what the client wants, and a market-data worker
/// opens or closes the session and reports back.
/// </summary>
public sealed class ProviderConnectionService(
    IAppDbContext db,
    IAuditLog audit,
    IRequestContext ctx,
    IEntitlementService entitlements,
    IProviderRegistry registry,
    ProviderCredentialVault vault,
    IOptions<MarketDataOptions> options,
    TimeProvider clock,
    ILogger<ProviderConnectionService> logger)
{
    public const string CredentialsUnreadable = "CREDENTIALS_UNREADABLE";

    private const string ResourceType = "provider_connection";

    public async Task<IReadOnlyList<ProviderDto>> ListProvidersAsync(CancellationToken ct)
    {
        ctx.RequireTenantId();
        var enabled = await db.Providers.AsNoTracking().ToDictionaryAsync(p => p.Code, p => p.Enabled, ct);
        return registry.Descriptors
            .Select(d => ProviderMapping.ToDto(d, enabled.GetValueOrDefault(d.Code)))
            .OrderByDescending(p => p.Enabled)
            .ThenBy(p => p.Synthetic)
            .ThenBy(p => p.DisplayName, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    public ProviderCapabilitiesDto GetCapabilities(string code)
    {
        ctx.RequireTenantId();
        var d = registry.Find(code) ?? throw ProviderNotFound();
        return ProviderMapping.ToDto(d.Code, d.IsSynthetic, d.Capabilities);
    }

    public async Task<IReadOnlyList<ProviderConnectionDto>> ListAsync(CancellationToken ct)
    {
        ctx.RequireTenantId();
        var rows = await db.ProviderConnections.AsNoTracking().OrderBy(c => c.CreatedAt).ToListAsync(ct);
        return rows.Select(c => ProviderMapping.ToDto(c, registry.Find(c.ProviderCode))).ToList();
    }

    public async Task<ProviderConnectionDto> GetAsync(Guid id, CancellationToken ct)
    {
        var c = await LoadAsync(id, track: false, ct);
        return ProviderMapping.ToDto(c, registry.Find(c.ProviderCode));
    }

    public async Task<ProviderConnectionDto> CreateAsync(CreateProviderConnectionRequest request, CancellationToken ct)
    {
        ctx.RequireTenantPermission(TenantPermissions.CanManageDataConnections);
        var tenantId = ctx.RequireTenantId();
        var now = clock.GetUtcNow();
        var descriptor = registry.Find(request.ProviderCode) ?? throw ProviderNotFound();
        var provider = await RequireUsableProviderAsync(descriptor, ct);
        var environment = ParseEnvironment(descriptor, request.Environment);
        var fields = ProviderFieldValidator.Validate(descriptor, request.Settings, request.Secrets);

        var licence = await entitlements.GetAsync(tenantId, ct);
        RequireLicence(licence);
        var limit = licence.Limit(LimitKeys.MaxProviderConnections);
        var count = await db.ProviderConnections.CountAsync(ct);
        if (count >= limit)
        {
            audit.Record(AuditActions.ProviderConnectionLimitReached, ResourceType, null, new Dictionary<string, string?>
            {
                ["provider"] = descriptor.Code,
                ["limit"] = limit.ToString(System.Globalization.CultureInfo.InvariantCulture),
            });
            await db.SaveChangesAsync(ct);
            throw AppException.Conflict("PLAN_LIMIT_REACHED", $"Your plan allows {limit} data connection{(limit == 1 ? string.Empty : "s")}. Delete one or upgrade your plan.");
        }

        var name = request.DisplayName.Trim();
        await RequireUniqueNameAsync(name, exceptId: null, ct);

        var id = Guid.NewGuid();
        ProviderConnection connection;
        try
        {
            connection = new ProviderConnection(
                id,
                tenantId,
                provider.Id,
                descriptor.Code,
                name,
                environment,
                fields.Settings,
                vault.Encrypt(tenantId, id, descriptor.Code, fields.Secrets),
                ProviderCredentialVault.Hints(fields.Secrets),
                now);
        }
        catch (DomainException ex)
        {
            throw AppException.Validation(ex.Code, ex.Message);
        }

        db.ProviderConnections.Add(connection);
        audit.Record(AuditActions.ProviderConnectionCreated, ResourceType, id.ToString(), new Dictionary<string, string?>
        {
            ["provider"] = descriptor.Code,
            ["environment"] = environment.ToString(),
            ["name"] = connection.DisplayName,
            ["secretFields"] = string.Join(',', fields.Secrets.Keys.Order(StringComparer.Ordinal)),
        });
        await SaveAsync(ct);
        return ProviderMapping.ToDto(connection, descriptor);
    }

    public async Task<ProviderConnectionDto> UpdateAsync(Guid id, UpdateProviderConnectionRequest request, CancellationToken ct)
    {
        ctx.RequireTenantPermission(TenantPermissions.CanManageDataConnections);
        var c = await LoadAsync(id, track: true, ct);
        var now = clock.GetUtcNow();
        var changes = new Dictionary<string, string?>();
        try
        {
            if (request.DisplayName is { } rawName && rawName.Trim() != c.DisplayName)
            {
                await RequireUniqueNameAsync(rawName.Trim(), c.Id, ct);
                c.Rename(rawName, now);
                changes["name"] = c.DisplayName;
            }
        }
        catch (DomainException ex)
        {
            throw AppException.Validation(ex.Code, ex.Message);
        }

        if (request.SelectedSegments is { } selection)
        {
            var descriptor = registry.Find(c.ProviderCode);
            var capabilities = ProviderMapping.ReadCapabilities(c.CapabilitiesJson) ?? descriptor?.Capabilities ?? ProviderCapabilities.None;
            var errors = new Dictionary<string, string[]>(StringComparer.Ordinal);
            foreach (var (exchange, segments) in selection)
            {
                foreach (var segment in segments.Where(s => !capabilities.HasSegment(exchange, s)))
                {
                    errors[$"selectedSegments.{exchange}"] = [$"Segment '{segment}' is not available on exchange '{exchange}' for this connection."];
                }
            }

            if (errors.Count > 0)
            {
                throw AppException.Validation("SEGMENT_UNKNOWN", "Choose only segments this connection offers.", errors);
            }

            c.SelectSegments(selection.Where(kv => kv.Value.Count > 0).ToDictionary(kv => kv.Key, kv => kv.Value.ToList()), now);
            changes["segments"] = string.Join(';', c.SelectedSegments.Select(kv => $"{kv.Key}:{string.Join(',', kv.Value)}"));
        }

        if (changes.Count > 0)
        {
            audit.Record(AuditActions.ProviderConnectionUpdated, ResourceType, c.Id.ToString(), changes);
            await SaveAsync(ct);
        }

        return ProviderMapping.ToDto(c, registry.Find(c.ProviderCode));
    }

    public async Task<ProviderConnectionDto> ReplaceCredentialsAsync(Guid id, ReplaceProviderCredentialsRequest request, CancellationToken ct)
    {
        ctx.RequireTenantPermission(TenantPermissions.CanManageDataConnections);
        var c = await LoadAsync(id, track: true, ct);
        var descriptor = registry.Find(c.ProviderCode) ?? throw ProviderUnavailable(null);
        var fields = ProviderFieldValidator.Validate(descriptor, request.Settings, request.Secrets);
        var now = clock.GetUtcNow();
        try
        {
            c.ReplaceCredentials(vault.Encrypt(c.TenantId, c.Id, c.ProviderCode, fields.Secrets), ProviderCredentialVault.Hints(fields.Secrets), fields.Settings, now);
        }
        catch (DomainException ex)
        {
            throw AppException.Conflict(ex.Code, ex.Message);
        }

        // Entitlements were reported for the old credentials; the next successful test reports them again.
        db.ProviderEntitlements.RemoveRange(await db.ProviderEntitlements.Where(e => e.ProviderConnectionId == c.Id).ToListAsync(ct));
        audit.Record(AuditActions.ProviderConnectionCredentialsReplaced, ResourceType, c.Id.ToString(), new Dictionary<string, string?>
        {
            ["secretFields"] = string.Join(',', fields.Secrets.Keys.Order(StringComparer.Ordinal)),
        });
        await SaveAsync(ct);
        return ProviderMapping.ToDto(c, descriptor);
    }

    public async Task<ConnectionTestResponse> TestAsync(Guid id, CancellationToken ct)
    {
        ctx.RequireTenantPermission(TenantPermissions.CanManageDataConnections);
        var c = await LoadAsync(id, track: true, ct);
        var descriptor = registry.Find(c.ProviderCode);
        var adapter = registry.GetAdapter(c.ProviderCode) ?? throw ProviderUnavailable(descriptor);
        await RequireUsableProviderAsync(adapter.Descriptor, ct);
        if (adapter.Descriptor.TestOpensSession && adapter.Descriptor.Capabilities.Limits.MaxSessionsPerConnection == 1
            && c.DesiredState == ConnectionDesiredState.Connected)
        {
            throw AppException.Conflict(
                "TEST_WHILE_CONNECTED",
                $"{adapter.Descriptor.DisplayName} allows one session per key, so testing now would disconnect the live session. Disconnect first, then test.");
        }

        var timeoutSeconds = Math.Max(1, options.Value.TestTimeoutSeconds);
        var started = clock.GetTimestamp();
        ConnectionTestResult result;
        using (var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(timeoutSeconds), clock))
        using (var linked = CancellationTokenSource.CreateLinkedTokenSource(ct, timeout.Token))
        {
            try
            {
                result = await adapter.TestConnectionAsync(vault.BuildConfig(c), linked.Token);
            }
            catch (OperationCanceledException) when (timeout.IsCancellationRequested && !ct.IsCancellationRequested)
            {
                result = ConnectionTestResult.Failed(ProviderErrorCodes.Timeout, $"The provider did not answer within {timeoutSeconds} seconds.");
            }
            catch (ProviderException ex)
            {
                result = ConnectionTestResult.Failed(ex.Code, ex.Message);
            }
            catch (System.Security.Cryptography.CryptographicException)
            {
                // Wrong key ring, a retired key version, or ciphertext that does not belong to this row.
                result = ConnectionTestResult.Failed(CredentialsUnreadable, "The stored credentials cannot be decrypted with this installation's keys. Enter them again.");
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                // Vendor exception messages can contain URLs or tokens: log only the type.
                logger.LogWarning("Connection test for {ConnectionId} failed with {ExceptionType}", c.Id, ex.GetType().Name);
                result = ConnectionTestResult.Failed(ProviderErrorCodes.ProviderError, "The provider returned an unexpected error.");
            }
        }

        var latency = (int)Math.Min(int.MaxValue, clock.GetElapsedTime(started).TotalMilliseconds);
        var now = clock.GetUtcNow();
        var capabilitiesJson = result.Succeeded && result.AccountCapabilities is { } caps
            ? JsonSerializer.Serialize(caps, MarketDataJson.Options)
            : null;
        c.RecordTestResult(result.Succeeded, result.ErrorCode ?? (result.Succeeded ? null : ProviderErrorCodes.ProviderError), result.Message, latency, capabilitiesJson, now);

        var granted = 0;
        if (result.Succeeded)
        {
            db.ProviderEntitlements.RemoveRange(await db.ProviderEntitlements.Where(e => e.ProviderConnectionId == c.Id).ToListAsync(ct));
            foreach (var g in result.Entitlements.DistinctBy(g => (g.ExchangeCode.ToUpperInvariant(), g.SegmentCode.ToUpperInvariant(), g.DataType)))
            {
                db.ProviderEntitlements.Add(new ProviderEntitlement(
                    Guid.NewGuid(), c.TenantId, c.Id, g.ExchangeCode, g.SegmentCode, g.DataType, EntitlementStatus.Active,
                    g.ValidFrom ?? now, g.ValidTo, EntitlementSource.ProviderReported, now));
                granted++;
            }
        }

        audit.Record(AuditActions.ProviderConnectionTested, ResourceType, c.Id.ToString(), new Dictionary<string, string?>
        {
            ["result"] = result.Succeeded ? "succeeded" : "failed",
            ["code"] = c.LastTestErrorCode,
            ["latencyMs"] = latency.ToString(System.Globalization.CultureInfo.InvariantCulture),
            ["entitlements"] = granted.ToString(System.Globalization.CultureInfo.InvariantCulture),
        });
        await SaveAsync(ct);
        return new ConnectionTestResponse(
            result.Succeeded, c.LastTestErrorCode, c.LastTestMessage, latency, granted, ProviderMapping.ToDto(result.RateLimit), ProviderMapping.ToDto(c, descriptor));
    }

    public async Task<ProviderConnectionDto> ConnectAsync(Guid id, CancellationToken ct)
    {
        ctx.RequireTenantPermission(TenantPermissions.CanManageDataConnections);
        var tenantId = ctx.RequireTenantId();
        var c = await LoadAsync(id, track: true, ct);
        var descriptor = registry.Find(c.ProviderCode);
        var adapter = registry.GetAdapter(c.ProviderCode) ?? throw ProviderUnavailable(descriptor);
        await RequireUsableProviderAsync(adapter.Descriptor, ct);

        var licence = await entitlements.GetAsync(tenantId, ct);
        RequireLicence(licence);
        if (c.DesiredState != ConnectionDesiredState.Connected)
        {
            // After a plan downgrade a tenant may hold more connections than it may run at once.
            var limit = licence.Limit(LimitKeys.MaxProviderConnections);
            var running = await db.ProviderConnections.CountAsync(x => x.DesiredState == ConnectionDesiredState.Connected && x.Id != c.Id, ct);
            if (running >= limit)
            {
                throw AppException.Conflict("PLAN_LIMIT_REACHED", $"Your plan allows {limit} active data connection{(limit == 1 ? string.Empty : "s")}. Disconnect another one first.");
            }
        }

        bool changed;
        try
        {
            changed = c.RequestConnect(clock.GetUtcNow());
        }
        catch (DomainException ex)
        {
            throw AppException.Conflict(ex.Code, ex.Message);
        }

        if (changed)
        {
            audit.Record(AuditActions.ProviderConnectionConnectRequested, ResourceType, c.Id.ToString(), new Dictionary<string, string?> { ["provider"] = c.ProviderCode });
            await SaveAsync(ct);
        }

        return ProviderMapping.ToDto(c, descriptor);
    }

    public async Task<ProviderConnectionDto> DisconnectAsync(Guid id, CancellationToken ct)
    {
        ctx.RequireTenantPermission(TenantPermissions.CanManageDataConnections);
        var c = await LoadAsync(id, track: true, ct);
        if (c.RequestDisconnect(clock.GetUtcNow()))
        {
            audit.Record(AuditActions.ProviderConnectionDisconnectRequested, ResourceType, c.Id.ToString(), new Dictionary<string, string?> { ["provider"] = c.ProviderCode });
            await SaveAsync(ct);
        }

        return ProviderMapping.ToDto(c, registry.Find(c.ProviderCode));
    }

    /// <summary>
    /// Deletes the connection, its encrypted credentials and its entitlements. A worker still holding a session
    /// notices the row is gone at its next reconcile (seconds) and closes it. The audit trail is kept.
    /// </summary>
    public async Task DeleteAsync(Guid id, CancellationToken ct)
    {
        ctx.RequireTenantPermission(TenantPermissions.CanManageDataConnections);
        var c = await LoadAsync(id, track: true, ct);
        db.ProviderEntitlements.RemoveRange(await db.ProviderEntitlements.Where(e => e.ProviderConnectionId == c.Id).ToListAsync(ct));
        db.ProviderConnections.Remove(c);
        audit.Record(AuditActions.ProviderConnectionDeleted, ResourceType, c.Id.ToString(), new Dictionary<string, string?>
        {
            ["provider"] = c.ProviderCode,
            ["name"] = c.DisplayName,
            ["wasActive"] = c.IsActive ? "true" : "false",
        });
        await SaveAsync(ct);
    }

    public async Task<ProviderConnectionHealthDto> GetHealthAsync(Guid id, CancellationToken ct)
    {
        var c = await LoadAsync(id, track: false, ct);
        var now = clock.GetUtcNow();
        var staleAfter = Math.Max(1, options.Value.StaleAfterSeconds);
        int? age = c.LastHeartbeatAt is { } hb ? (int)Math.Max(0, (now - hb).TotalSeconds) : null;
        var sessionExpected = c.Status is ProviderConnectionStatus.Connected or ProviderConnectionStatus.Reconnecting or ProviderConnectionStatus.Disconnecting;
        var descriptor = registry.Find(c.ProviderCode);
        var accountCaps = ProviderMapping.ReadCapabilities(c.CapabilitiesJson);
        return new ProviderConnectionHealthDto(
            c.Id,
            c.Status.ToString(),
            c.DesiredState.ToString(),
            WaitingForWorker: c.Status == ProviderConnectionStatus.Connecting && c.SessionOwner is null,
            Stale: sessionExpected && (age is null || age > staleAfter),
            staleAfter,
            c.LastHeartbeatAt,
            age,
            c.LastConnectedAt,
            c.LastDisconnectedAt,
            c.EventsReceived,
            c.LastEventAt,
            c.ReconnectAttempts,
            c.NextRetryAt,
            ProviderMapping.LastError(c),
            ProviderMapping.ToDto(ProviderMapping.ReadRateLimit(c.RateLimitJson)),
            ProviderMapping.LastTest(c),
            accountCaps is null ? null : ProviderMapping.ToDto(c.ProviderCode, descriptor?.IsSynthetic ?? false, accountCaps),
            now);
    }

    public async Task<IReadOnlyList<ProviderEntitlementDto>> GetEntitlementsAsync(Guid id, CancellationToken ct)
    {
        var c = await LoadAsync(id, track: false, ct);
        var now = clock.GetUtcNow();
        var rows = await db.ProviderEntitlements.AsNoTracking()
            .Where(e => e.ProviderConnectionId == c.Id)
            .OrderBy(e => e.ExchangeCode).ThenBy(e => e.SegmentCode).ThenBy(e => e.DataType)
            .ToListAsync(ct);
        return rows.Select(e => ProviderMapping.ToDto(e, now)).ToList();
    }

    private async Task<ProviderConnection> LoadAsync(Guid id, bool track, CancellationToken ct)
    {
        ctx.RequireTenantId();
        var query = track ? db.ProviderConnections : db.ProviderConnections.AsNoTracking();

        // The tenant query filter applies: another tenant's id is indistinguishable from one that does not exist.
        return await query.SingleOrDefaultAsync(c => c.Id == id, ct)
            ?? throw AppException.NotFound("CONNECTION_NOT_FOUND", "Data connection not found.");
    }

    private async Task<Provider> RequireUsableProviderAsync(ProviderDescriptor descriptor, CancellationToken ct)
    {
        if (!descriptor.Availability.IsUsable())
        {
            throw ProviderUnavailable(descriptor);
        }

        var provider = await db.Providers.SingleOrDefaultAsync(p => p.Code == descriptor.Code, ct);
        return provider is { Enabled: true } ? provider : throw ProviderUnavailable(descriptor);
    }

    private async Task RequireUniqueNameAsync(string name, Guid? exceptId, CancellationToken ct)
    {
        var lowered = name.ToLowerInvariant();
#pragma warning disable CA1862 // Translated to SQL lower(); string.Equals with a StringComparison cannot be translated.
        var taken = await db.ProviderConnections.AnyAsync(c => c.DisplayName.ToLower() == lowered && c.Id != exceptId, ct);
#pragma warning restore CA1862
        if (taken)
        {
            throw AppException.Conflict("CONNECTION_NAME_TAKEN", "Another data connection already has this name.");
        }
    }

    private async Task SaveAsync(CancellationToken ct)
    {
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException ex) when (db.IsUniqueViolation(ex))
        {
            throw AppException.Conflict("CONNECTION_NAME_TAKEN", "Another data connection already has this name.");
        }
    }

    private static void RequireLicence(Entitlements licence)
    {
        if (licence.Limits.Count == 0)
        {
            throw AppException.Forbidden("LICENCE_REQUIRED", "Your workspace needs an active licence to use data connections.");
        }
    }

    private static ProviderEnvironment ParseEnvironment(ProviderDescriptor descriptor, string? value)
    {
        if (Enum.TryParse<ProviderEnvironment>(value, ignoreCase: true, out var env) && Enum.IsDefined(env) && descriptor.Environments.Contains(env))
        {
            return env;
        }

        var allowed = string.Join(" or ", descriptor.Environments);
        throw AppException.Validation("ENVIRONMENT_NOT_SUPPORTED", $"{descriptor.DisplayName} supports {allowed}.");
    }

    private static AppException ProviderNotFound() => AppException.NotFound("PROVIDER_NOT_FOUND", "No such data provider.");

    private static AppException ProviderUnavailable(ProviderDescriptor? d) =>
        AppException.Conflict(ProviderErrorCodes.Unavailable, d?.AvailabilityNote ?? "This data provider is not available in this installation.");
}
