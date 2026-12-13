using System.Security.Cryptography;
using System.Text.Json;
using TradeStation.Application.Abstractions;
using TradeStation.Domain.MarketData;
using TradeStation.Domain.Security;

namespace TradeStation.Application.MarketData;

/// <summary>
/// Encrypts a connection's secret fields as one JSON document with AES-256-GCM (via <see cref="ISecretProtector"/>,
/// whose keys live outside the database). The associated data binds the ciphertext to the tenant, the connection
/// and the provider, so copying it to another row or tenant makes decryption fail.
/// </summary>
public sealed class ProviderCredentialVault(ISecretProtector protector)
{
    public static string AssociatedData(Guid tenantId, Guid connectionId, string providerCode) =>
        $"tenant:{tenantId:N}:provider-connection:{connectionId:N}:{providerCode}:credentials";

    public EncryptedValue Encrypt(Guid tenantId, Guid connectionId, string providerCode, IReadOnlyDictionary<string, string> secrets)
    {
        var sorted = new SortedDictionary<string, string>(secrets.ToDictionary(kv => kv.Key, kv => kv.Value), StringComparer.Ordinal);
        var plaintext = JsonSerializer.SerializeToUtf8Bytes(sorted);
        try
        {
            return protector.Protect(plaintext, AssociatedData(tenantId, connectionId, providerCode));
        }
        finally
        {
            CryptographicOperations.ZeroMemory(plaintext);
        }
    }

    public ProviderSecrets Decrypt(ProviderConnection connection)
    {
        var plaintext = protector.Unprotect(connection.Credentials, AssociatedData(connection.TenantId, connection.Id, connection.ProviderCode));
        try
        {
            return new ProviderSecrets(JsonSerializer.Deserialize<Dictionary<string, string>>(plaintext) ?? []);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(plaintext);
        }
    }

    /// <summary>True when the credentials are not under the active key version.</summary>
    public bool NeedsRewrap(ProviderConnection connection) => connection.Credentials.KeyVersion != protector.ActiveKeyVersion;

    /// <summary>Decrypts with whichever key version wrote the value and encrypts again with the active one.</summary>
    public EncryptedValue Rewrap(ProviderConnection connection) =>
        Encrypt(connection.TenantId, connection.Id, connection.ProviderCode, Decrypt(connection).Reveal());

    public ProviderConnectionConfig BuildConfig(ProviderConnection connection) =>
        new(connection.Id, connection.TenantId, connection.ProviderCode, connection.Environment, connection.Settings, Decrypt(connection));

    /// <summary>
    /// What the client may see of each secret: the last four characters of values of 16 or more characters
    /// (enough to tell keys apart, too little to matter), otherwise nothing.
    /// </summary>
    public static Dictionary<string, string> Hints(IReadOnlyDictionary<string, string> secrets) =>
        secrets.ToDictionary(kv => kv.Key, kv => kv.Value.Length >= 16 ? "…" + kv.Value[^4..] : string.Empty, StringComparer.Ordinal);
}
