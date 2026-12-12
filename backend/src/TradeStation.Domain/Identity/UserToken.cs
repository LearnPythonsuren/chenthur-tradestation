namespace TradeStation.Domain.Identity;

/// <summary>Single-use token sent by e-mail (verification, password reset). Only its hash is stored.</summary>
public sealed class UserToken
{
    private UserToken()
    {
        TokenHash = string.Empty;
    }

    public UserToken(Guid id, Guid userId, UserTokenPurpose purpose, string tokenHash, DateTimeOffset now, TimeSpan lifetime)
    {
        Id = id;
        UserId = userId;
        Purpose = purpose;
        TokenHash = tokenHash;
        CreatedAt = now;
        ExpiresAt = now + lifetime;
    }

    public Guid Id { get; private set; }

    public Guid UserId { get; private set; }

    public UserTokenPurpose Purpose { get; private set; }

    public string TokenHash { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }

    public DateTimeOffset ExpiresAt { get; private set; }

    public DateTimeOffset? ConsumedAt { get; private set; }

    public bool IsUsable(DateTimeOffset now) => ConsumedAt is null && ExpiresAt > now;

    public void Consume(DateTimeOffset now) => ConsumedAt ??= now;
}
