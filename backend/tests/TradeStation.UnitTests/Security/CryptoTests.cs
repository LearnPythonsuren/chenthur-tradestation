using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.Options;
using TradeStation.Application.Abstractions;
using TradeStation.Infrastructure.Security;

namespace TradeStation.UnitTests.Security;

public class Argon2idPasswordHasherTests
{
    private static Argon2idPasswordHasher Hasher(int m = 1024, int t = 1, int p = 1) =>
        new(Options.Create(new PasswordHashingOptions { MemoryKiB = m, Iterations = t, Parallelism = p }));

    [Fact]
    public void Hash_uses_phc_format_with_unique_salts()
    {
        var h = Hasher();
        var a = h.Hash("correct horse battery staple");
        var b = h.Hash("correct horse battery staple");
        Assert.StartsWith("$argon2id$v=19$m=1024,t=1,p=1$", a);
        Assert.NotEqual(a, b);
    }

    [Fact]
    public void Verify_accepts_correct_and_rejects_wrong_password()
    {
        var h = Hasher();
        var hash = h.Hash("correct horse battery staple");
        Assert.Equal(PasswordVerification.Success, h.Verify(hash, "correct horse battery staple"));
        Assert.Equal(PasswordVerification.Failed, h.Verify(hash, "correct horse battery stapl"));
    }

    [Fact]
    public void Verify_requests_rehash_when_parameters_were_strengthened()
    {
        var hash = Hasher(m: 1024, t: 1).Hash("correct horse battery staple");
        Assert.Equal(PasswordVerification.SuccessRehashNeeded, Hasher(m: 2048, t: 2).Verify(hash, "correct horse battery staple"));
    }

    [Theory]
    [InlineData("")]
    [InlineData("plaintext")]
    [InlineData("$argon2i$v=19$m=1024,t=1,p=1$c2FsdHNhbHQ$aGFzaGhhc2hoYXNoaGFzaA")]
    [InlineData("$argon2id$v=19$m=x,t=1,p=1$c2FsdHNhbHQ$aGFzaGhhc2hoYXNoaGFzaA")]
    public void Verify_fails_closed_on_malformed_hashes(string hash) =>
        Assert.Equal(PasswordVerification.Failed, Hasher().Verify(hash, "anything"));
}

public class AesGcmSecretProtectorTests
{
    private static string NewKey() => Convert.ToBase64String(RandomNumberGenerator.GetBytes(32));

    private static AesGcmSecretProtector Protector(string active, Dictionary<string, string> keys) =>
        new(Options.Create(new SecretsOptions { KeyVersion = active, Keys = keys }));

    [Fact]
    public void Round_trips_and_does_not_store_plaintext()
    {
        var p = Protector("v1", new() { ["v1"] = NewKey() });
        var secret = Encoding.UTF8.GetBytes("api-secret-value-123");
        var enc = p.Protect(secret, "conn:1");
        Assert.Equal("v1", enc.KeyVersion);
        Assert.Equal(12, enc.Nonce.Length);
        Assert.Equal(16, enc.Tag.Length);
        Assert.NotEqual(secret, enc.Ciphertext);
        Assert.Equal(secret, p.Unprotect(enc, "conn:1"));
    }

    [Fact]
    public void Nonces_are_unique_per_encryption()
    {
        var p = Protector("v1", new() { ["v1"] = NewKey() });
        var a = p.Protect("same"u8, "x");
        var b = p.Protect("same"u8, "x");
        Assert.NotEqual(a.Nonce, b.Nonce);
        Assert.NotEqual(a.Ciphertext, b.Ciphertext);
    }

    [Fact]
    public void Ciphertext_bound_to_associated_data_cannot_be_moved_to_another_record()
    {
        var p = Protector("v1", new() { ["v1"] = NewKey() });
        var enc = p.Protect("secret"u8, "user:A");
        Assert.ThrowsAny<CryptographicException>(() => p.Unprotect(enc, "user:B"));
    }

    [Fact]
    public void Tampering_is_detected()
    {
        var p = Protector("v1", new() { ["v1"] = NewKey() });
        var enc = p.Protect("secret"u8, "x");
        enc.Ciphertext[0] ^= 0xFF;
        Assert.ThrowsAny<CryptographicException>(() => p.Unprotect(enc, "x"));
    }

    [Fact]
    public void Rotation_new_writes_use_new_key_and_old_ciphertext_still_decrypts()
    {
        var k1 = NewKey();
        var k2 = NewKey();
        var before = Protector("v1", new() { ["v1"] = k1 }).Protect("old-secret"u8, "x");
        var rotated = Protector("v2", new() { ["v1"] = k1, ["v2"] = k2 });
        Assert.Equal("old-secret"u8.ToArray(), rotated.Unprotect(before, "x"));
        Assert.Equal("v2", rotated.Protect("new"u8, "x").KeyVersion);
    }

    [Fact]
    public void Retired_key_version_cannot_decrypt()
    {
        var before = Protector("v1", new() { ["v1"] = NewKey() }).Protect("s"u8, "x");
        var withoutV1 = Protector("v2", new() { ["v2"] = NewKey() });
        Assert.ThrowsAny<CryptographicException>(() => withoutV1.Unprotect(before, "x"));
    }

    [Fact]
    public void Rejects_missing_active_key_and_wrong_key_length()
    {
        Assert.Throws<InvalidOperationException>(() => Protector("v1", new()));
        Assert.Throws<InvalidOperationException>(() => Protector("v1", new() { ["v1"] = Convert.ToBase64String(new byte[16]) }));
        Assert.Throws<InvalidOperationException>(() => Protector("v1", new() { ["v1"] = "not base64!" }));
    }
}

public class SecureHasherTests
{
    private static SecureHasher Hasher(byte[] pepper) =>
        new(Options.Create(new HashingOptions { HashingPepper = Convert.ToBase64String(pepper) }));

    [Fact]
    public void Keyed_hash_depends_on_pepper_and_purpose()
    {
        var a = Hasher(RandomNumberGenerator.GetBytes(32));
        var b = Hasher(RandomNumberGenerator.GetBytes(32));
        Assert.NotEqual(a.KeyedHash("ip", "10.0.0.1"), b.KeyedHash("ip", "10.0.0.1"));
        Assert.NotEqual(a.KeyedHash("ip", "10.0.0.1"), a.KeyedHash("device", "10.0.0.1"));
        Assert.Equal(a.KeyedHash("ip", "10.0.0.1"), a.KeyedHash("ip", "10.0.0.1"));
    }

    [Fact]
    public void Token_hash_is_sha256_hex()
    {
        var h = Hasher(RandomNumberGenerator.GetBytes(32));
        Assert.Equal("ba7816bf8f01cfea414140de5dae2223b00361a396177a9cb410ff61f20015ad", h.HashToken("abc"));
    }

    [Fact]
    public void Rejects_short_pepper() => Assert.Throws<InvalidOperationException>(() => Hasher(new byte[8]));
}
