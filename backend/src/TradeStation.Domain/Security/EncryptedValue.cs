namespace TradeStation.Domain.Security;

/// <summary>
/// AES-256-GCM ciphertext plus what is needed to decrypt it, except the key itself.
/// The key lives outside the database and is identified by <see cref="KeyVersion"/> so keys can rotate.
/// </summary>
public sealed class EncryptedValue
{
    private EncryptedValue()
    {
        Ciphertext = [];
        Nonce = [];
        Tag = [];
        KeyVersion = string.Empty;
    }

    public EncryptedValue(byte[] ciphertext, byte[] nonce, byte[] tag, string keyVersion)
    {
        Ciphertext = ciphertext;
        Nonce = nonce;
        Tag = tag;
        KeyVersion = keyVersion;
    }

    public byte[] Ciphertext { get; private set; }

    public byte[] Nonce { get; private set; }

    public byte[] Tag { get; private set; }

    public string KeyVersion { get; private set; }
}
