using TradeStation.Domain.Common;
using TradeStation.Domain.Security;

namespace TradeStation.Domain.MarketData;

/// <summary>
/// A tenant's connection to a market-data provider, using the tenant's own credentials.
/// <para>
/// The API changes what the client wants (<see cref="DesiredState"/>) and the client-facing fields here.
/// The market-data worker owns the session and reports what it observes (status, heartbeat, errors) with
/// conditional updates, so the two never overwrite each other's decisions. Credentials are stored only as
/// AES-256-GCM ciphertext bound to this tenant and connection.
/// </para>
/// </summary>
public sealed class ProviderConnection
{
    public const int MaxDisplayNameLength = 100;
    public const int MaxErrorMessageLength = 300;

    private ProviderConnection()
    {
        ProviderCode = string.Empty;
        DisplayName = string.Empty;
        Settings = [];
        CredentialHints = [];
        SelectedSegments = [];
        Credentials = null!;
    }

    public ProviderConnection(
        Guid id,
        Guid tenantId,
        Guid providerId,
        string providerCode,
        string displayName,
        ProviderEnvironment environment,
        Dictionary<string, string> settings,
        EncryptedValue credentials,
        Dictionary<string, string> credentialHints,
        DateTimeOffset now)
    {
        Id = id;
        TenantId = tenantId;
        ProviderId = providerId;
        ProviderCode = Provider.NormalizeCode(providerCode);
        DisplayName = Guard.NotBlank(displayName, "Connection name", MaxDisplayNameLength);
        Environment = environment;
        Settings = new Dictionary<string, string>(settings, StringComparer.Ordinal);
        Credentials = credentials;
        CredentialHints = new Dictionary<string, string>(credentialHints, StringComparer.Ordinal);
        SelectedSegments = [];
        Status = ProviderConnectionStatus.Untested;
        DesiredState = ConnectionDesiredState.Disconnected;
        CredentialsUpdatedAt = now;
        CreatedAt = now;
        UpdatedAt = now;
    }

    public Guid Id { get; private set; }

    public Guid TenantId { get; private set; }

    public Guid ProviderId { get; private set; }

    /// <summary>Copied from the provider so ciphertext can be bound to it and sessions can find their adapter.</summary>
    public string ProviderCode { get; private set; }

    public string DisplayName { get; private set; }

    public ProviderEnvironment Environment { get; private set; }

    public ProviderConnectionStatus Status { get; private set; }

    public ConnectionDesiredState DesiredState { get; private set; }

    /// <summary>Non-secret configuration fields. Returned to the client.</summary>
    public Dictionary<string, string> Settings { get; private set; }

    /// <summary>Secret fields as one encrypted JSON document. Never returned to the client.</summary>
    public EncryptedValue Credentials { get; private set; }

    /// <summary>Masked hints of secret fields (for example the last four characters of a long key).</summary>
    public Dictionary<string, string> CredentialHints { get; private set; }

    public DateTimeOffset CredentialsUpdatedAt { get; private set; }

    /// <summary>Exchange code to segment codes the client chose to use. Empty means "everything entitled".</summary>
    public Dictionary<string, List<string>> SelectedSegments { get; private set; }

    /// <summary>JSON of the capabilities the provider reported for this account at the last successful test.</summary>
    public string? CapabilitiesJson { get; private set; }

    public DateTimeOffset? LastTestedAt { get; private set; }

    public bool? LastTestSucceeded { get; private set; }

    public string? LastTestErrorCode { get; private set; }

    public string? LastTestMessage { get; private set; }

    public int? LastTestLatencyMs { get; private set; }

    public DateTimeOffset? LastConnectedAt { get; private set; }

    public DateTimeOffset? LastDisconnectedAt { get; private set; }

    public DateTimeOffset? LastHeartbeatAt { get; private set; }

    public string? LastErrorCode { get; private set; }

    public string? LastErrorMessage { get; private set; }

    public DateTimeOffset? LastErrorAt { get; private set; }

    public int ReconnectAttempts { get; private set; }

    public DateTimeOffset? NextRetryAt { get; private set; }

    /// <summary>Messages received in the current session.</summary>
    public long EventsReceived { get; private set; }

    public DateTimeOffset? LastEventAt { get; private set; }

    /// <summary>JSON of the provider's last reported rate-limit state.</summary>
    public string? RateLimitJson { get; private set; }

    /// <summary>Worker instance holding the session lease, if any.</summary>
    public string? SessionOwner { get; private set; }

    public DateTimeOffset? LeaseExpiresAt { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }

    public DateTimeOffset UpdatedAt { get; private set; }

    /// <summary>A session exists, is wanted, or is being opened or closed.</summary>
    public bool IsActive =>
        DesiredState == ConnectionDesiredState.Connected
        || Status is ProviderConnectionStatus.Connecting or ProviderConnectionStatus.Connected
            or ProviderConnectionStatus.Reconnecting or ProviderConnectionStatus.Disconnecting;

    /// <summary>The current credentials passed a test.</summary>
    public bool HasCurrentSuccessfulTest =>
        LastTestSucceeded == true && LastTestedAt is { } tested && tested >= CredentialsUpdatedAt;

    public void Rename(string displayName, DateTimeOffset now)
    {
        DisplayName = Guard.NotBlank(displayName, "Connection name", MaxDisplayNameLength);
        UpdatedAt = now;
    }

    public void SelectSegments(Dictionary<string, List<string>> selection, DateTimeOffset now)
    {
        SelectedSegments = selection.ToDictionary(
            kv => kv.Key.Trim().ToUpperInvariant(),
            kv => kv.Value.Select(s => s.Trim().ToUpperInvariant()).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToList(),
            StringComparer.Ordinal);
        UpdatedAt = now;
    }

    /// <summary>Replaces credentials. The connection must be disconnected; earlier test results no longer apply.</summary>
    public void ReplaceCredentials(
        EncryptedValue credentials,
        Dictionary<string, string> credentialHints,
        Dictionary<string, string> settings,
        DateTimeOffset now)
    {
        if (IsActive)
        {
            throw new DomainException("CONNECTION_ACTIVE", "Disconnect this connection before replacing its credentials.");
        }

        Credentials = credentials;
        CredentialHints = new Dictionary<string, string>(credentialHints, StringComparer.Ordinal);
        Settings = new Dictionary<string, string>(settings, StringComparer.Ordinal);
        CredentialsUpdatedAt = now;
        CapabilitiesJson = null;
        LastTestedAt = null;
        LastTestSucceeded = null;
        LastTestErrorCode = null;
        LastTestMessage = null;
        LastTestLatencyMs = null;
        LastErrorCode = null;
        LastErrorMessage = null;
        LastErrorAt = null;
        Status = ProviderConnectionStatus.Untested;
        UpdatedAt = now;
    }

    /// <summary>Re-encrypts the same credentials under another key version. Does not change test state.</summary>
    public void RewrapCredentials(EncryptedValue credentials) => Credentials = credentials;

    public void RecordTestResult(bool succeeded, string? errorCode, string? message, int latencyMs, string? capabilitiesJson, DateTimeOffset now)
    {
        LastTestedAt = now;
        LastTestSucceeded = succeeded;
        LastTestErrorCode = succeeded ? null : errorCode;
        LastTestMessage = Truncate(message);
        LastTestLatencyMs = Math.Max(0, latencyMs);
        if (succeeded)
        {
            CapabilitiesJson = capabilitiesJson;
        }

        // A test never disturbs a session that exists or is wanted; it only updates the test fields.
        if (!IsActive)
        {
            Status = succeeded ? ProviderConnectionStatus.Verified : ProviderConnectionStatus.TestFailed;
        }

        UpdatedAt = now;
    }

    /// <returns>False when a session is already wanted (the request is idempotent).</returns>
    public bool RequestConnect(DateTimeOffset now)
    {
        if (DesiredState == ConnectionDesiredState.Connected)
        {
            return false;
        }

        if (!HasCurrentSuccessfulTest)
        {
            throw new DomainException("CONNECTION_NOT_VERIFIED", "Test this connection successfully before connecting it.");
        }

        DesiredState = ConnectionDesiredState.Connected;
        Status = ProviderConnectionStatus.Connecting;
        ReconnectAttempts = 0;
        NextRetryAt = null;
        LastErrorCode = null;
        LastErrorMessage = null;
        LastErrorAt = null;
        UpdatedAt = now;
        return true;
    }

    /// <returns>False when nothing was connected or wanted (the request is idempotent).</returns>
    public bool RequestDisconnect(DateTimeOffset now)
    {
        if (!IsActive)
        {
            return false;
        }

        DesiredState = ConnectionDesiredState.Disconnected;
        NextRetryAt = null;
        if (SessionOwner is null)
        {
            // No worker holds a session, so there is nothing to close.
            Status = ProviderConnectionStatus.Disconnected;
            LastDisconnectedAt = now;
        }
        else
        {
            Status = ProviderConnectionStatus.Disconnecting;
        }

        UpdatedAt = now;
        return true;
    }

    public static string? Truncate(string? message) =>
        message is null ? null : message.Length <= MaxErrorMessageLength ? message : message[..MaxErrorMessageLength];
}
