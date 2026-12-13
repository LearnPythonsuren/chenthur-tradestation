namespace TradeStation.Domain.Identity;

/// <summary>One-time MFA recovery code. Only its hash is stored.</summary>
public sealed class MfaRecoveryCode
{
    private MfaRecoveryCode()
    {
        CodeHash = string.Empty;
    }

    public MfaRecoveryCode(Guid id, Guid userId, string codeHash, DateTimeOffset now)
    {
        Id = id;
        UserId = userId;
        CodeHash = codeHash;
        CreatedAt = now;
    }

    public Guid Id { get; private set; }

    public Guid UserId { get; private set; }

    public string CodeHash { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }

    public DateTimeOffset? UsedAt { get; private set; }

    public void MarkUsed(DateTimeOffset now) => UsedAt ??= now;
}
