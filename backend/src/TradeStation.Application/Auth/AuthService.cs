using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using TradeStation.Application.Abstractions;
using TradeStation.Application.Common;
using TradeStation.Application.Licensing;
using TradeStation.Application.Security;
using TradeStation.Contracts.Auth;
using TradeStation.Domain.Audit;
using TradeStation.Domain.Common;
using TradeStation.Domain.Identity;
using TradeStation.Domain.Tenancy;

namespace TradeStation.Application.Auth;

public sealed class AuthService
{
    private const string GenericAccepted = "If the details are valid, you will receive an e-mail shortly.";

    // Verified against when the e-mail is unknown, so response time does not reveal whether an account exists.
    private readonly Lazy<string> _dummyHash;
    private readonly IAppDbContext _db;
    private readonly IPasswordHasher _passwords;
    private readonly ITokenIssuer _tokens;
    private readonly ISecureHasher _hasher;
    private readonly IAuditLog _audit;
    private readonly IRequestContext _ctx;
    private readonly TimeProvider _clock;
    private readonly AuthOptions _auth;
    private readonly TenancyOptions _tenancy;
    private readonly FrontendOptions _frontend;
    private readonly SessionIssuer _sessions;
    private readonly LicenceProvisioning _licences;

    public AuthService(
        IAppDbContext db,
        IPasswordHasher passwords,
        ITokenIssuer tokens,
        ISecureHasher hasher,
        IAuditLog audit,
        IRequestContext ctx,
        TimeProvider clock,
        IOptions<AuthOptions> auth,
        IOptions<TenancyOptions> tenancy,
        IOptions<FrontendOptions> frontend,
        SessionIssuer sessions,
        LicenceProvisioning licences)
    {
        _db = db;
        _passwords = passwords;
        _tokens = tokens;
        _hasher = hasher;
        _audit = audit;
        _ctx = ctx;
        _clock = clock;
        _auth = auth.Value;
        _tenancy = tenancy.Value;
        _frontend = frontend.Value;
        _sessions = sessions;
        _licences = licences;
        _dummyHash = new Lazy<string>(() => passwords.Hash("timing-equaliser-not-a-real-password"));
    }

    /// <summary>
    /// Creates a tenant, its owner and (if configured) a trial licence. The response is identical whether
    /// or not the e-mail is already registered, so registration cannot be used to enumerate accounts.
    /// </summary>
    public async Task<AcceptedResponse> RegisterAsync(RegisterRequest request, CancellationToken ct)
    {
        var email = NormalizeEmailOrThrow(request.Email);
        EnsurePasswordPolicy(request.Password, email);
        var timezone = string.IsNullOrWhiteSpace(request.Timezone) ? _tenancy.DefaultTimezone : request.Timezone.Trim();
        if (!TimeZones.IsValidIana(timezone))
        {
            throw AppException.Validation("VALIDATION_TIMEZONE", "Time zone is not a valid IANA identifier.");
        }

        var existing = await _db.Users.SingleOrDefaultAsync(u => u.Email == email, ct);
        if (existing is not null)
        {
            _audit.Record(AuditActions.RegisterDuplicate, "user", existing.Id.ToString(), tenantId: null, actorUserId: null);
            await _db.SaveChangesAsync(ct);
            await _sessions.TrySendAsync(EmailTemplates.AlreadyRegistered(email, Link("/login"), Link("/forgot-password")), ct);
            return new AcceptedResponse(GenericAccepted);
        }

        var now = _clock.GetUtcNow();
        var displayName = request.DisplayName.Trim();
        var tenant = new Tenant(
            Guid.NewGuid(),
            string.IsNullOrWhiteSpace(request.TenantName) ? $"{displayName}'s workspace" : request.TenantName.Trim(),
            TenantType.Individual,
            _tenancy.DeploymentMode,
            timezone,
            now);
        var user = new User(Guid.NewGuid(), email, _passwords.Hash(request.Password), displayName, now);
        _db.Tenants.Add(tenant);
        _db.Users.Add(user);
        _db.TenantUsers.Add(new TenantUser(tenant.Id, user.Id, TenantRole.TenantOwner, now));
        var trial = await _licences.CreateTrialAsync(tenant.Id, now, ct);
        var verifyToken = CreateUserToken(user.Id, UserTokenPurpose.EmailVerification, TimeSpan.FromHours(_auth.EmailVerificationHours), now);
        _audit.Record(
            AuditActions.Register,
            "user",
            user.Id.ToString(),
            new Dictionary<string, string?> { ["trialLicenceId"] = trial?.Id.ToString() },
            tenant.Id,
            user.Id);

        try
        {
            await _db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException ex) when (_db.IsUniqueViolation(ex))
        {
            // Concurrent registration with the same e-mail: respond exactly as for a duplicate.
            return new AcceptedResponse(GenericAccepted);
        }

        await _sessions.TrySendAsync(
            EmailTemplates.VerifyEmail(email, displayName, Link($"/verify-email?token={verifyToken}"), _auth.EmailVerificationHours), ct);
        return new AcceptedResponse(GenericAccepted);
    }

    public async Task<LoginResult> LoginAsync(LoginRequest request, CancellationToken ct)
    {
        var now = _clock.GetUtcNow();
        string email;
        try
        {
            email = User.NormalizeEmail(request.Email);
        }
        catch (DomainException)
        {
            throw InvalidCredentials();
        }

        var user = await _db.Users.SingleOrDefaultAsync(u => u.Email == email, ct);
        if (user is null)
        {
            _passwords.Verify(_dummyHash.Value, request.Password ?? string.Empty);
            _audit.Record(
                AuditActions.LoginFailed,
                "user",
                null,
                new Dictionary<string, string?> { ["reason"] = "unknown_email", ["emailHash"] = _hasher.KeyedHash("email", email) },
                tenantId: null,
                actorUserId: null);
            await _db.SaveChangesAsync(ct);
            throw InvalidCredentials();
        }

        if (user.IsLockedOut(now))
        {
            throw AccountLocked(user, now);
        }

        var verification = _passwords.Verify(user.PasswordHash, request.Password ?? string.Empty);
        if (verification == PasswordVerification.Failed || user.Status != UserStatus.Active)
        {
            await RegisterFailureAsync(user, now, user.Status != UserStatus.Active ? "disabled" : "bad_password", ct);
            throw InvalidCredentials();
        }

        if (verification == PasswordVerification.SuccessRehashNeeded)
        {
            user.UpgradePasswordHash(_passwords.Hash(request.Password!), now);
        }

        if (_auth.RequireVerifiedEmail && !user.IsEmailVerified)
        {
            user.RegisterSuccessfulSignIn(now);
            _audit.Record(AuditActions.LoginBlockedUnverified, "user", user.Id.ToString(), tenantId: await HomeTenantAsync(user.Id, ct), actorUserId: user.Id);
            await _db.SaveChangesAsync(ct);
            throw AppException.Forbidden("AUTH_EMAIL_NOT_VERIFIED", "Verify your e-mail address before signing in.");
        }

        var membership = await FindDefaultMembershipAsync(user.Id, ct);
        var device = new DeviceInfo(request.DeviceId, request.DeviceName);

        if (user.MfaEnabled)
        {
            // Password is correct; the failed-attempt counter keeps running until MFA also succeeds.
            await _db.SaveChangesAsync(ct);
            var challenge = _tokens.IssueMfaChallenge(new MfaChallenge(user.Id, membership.TenantId, device.DeviceId ?? string.Empty, device.DeviceName));
            return new LoginResult(true, challenge.Token, null);
        }

        var tokens = await _sessions.StartSessionAsync(user, membership, device, ["pwd"], ct);
        return new LoginResult(false, null, tokens);
    }

    /// <summary>
    /// Rotates a refresh token. Presenting a token that was already rotated is treated as theft:
    /// the whole session family is revoked and the event is audited.
    /// </summary>
    public async Task<SessionTokens> RefreshAsync(string? refreshToken, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(refreshToken))
        {
            throw InvalidRefresh();
        }

        var now = _clock.GetUtcNow();
        var hash = _hasher.HashToken(refreshToken);
        var token = await _db.RefreshTokens.SingleOrDefaultAsync(t => t.TokenHash == hash, ct) ?? throw InvalidRefresh();

        if (token.RevokedAt is not null)
        {
            if (token.WasRotated)
            {
                await RevokeFamilyAsync(token.UserId, token.FamilyId, RefreshToken.ReasonReuseDetected, now, ct);
                _audit.Record(
                    AuditActions.RefreshReuseDetected,
                    "session",
                    token.FamilyId.ToString(),
                    tenantId: token.TenantId,
                    actorUserId: token.UserId);
                await _db.SaveChangesAsync(ct);
            }

            throw InvalidRefresh();
        }

        if (token.ExpiresAt <= now)
        {
            throw InvalidRefresh();
        }

        var user = await _db.Users.SingleAsync(u => u.Id == token.UserId, ct);
        var membership = await _db.TenantUsers.IgnoreQueryFilters()
            .Include(m => m.Tenant)
            .SingleOrDefaultAsync(m => m.UserId == token.UserId && m.TenantId == token.TenantId, ct);
        if (user.Status != UserStatus.Active || membership is null || membership.Status != MembershipStatus.Active
            || membership.Tenant is null || !membership.Tenant.IsActive)
        {
            await RevokeFamilyAsync(token.UserId, token.FamilyId, RefreshToken.ReasonSessionRevoked, now, ct);
            await _db.SaveChangesAsync(ct);
            throw InvalidRefresh();
        }

        var raw = SecureTokens.NewUrlToken();
        var ipHash = _ctx.IpAddress is null ? null : _hasher.KeyedHash("ip", _ctx.IpAddress);
        var next = token.Rotate(Guid.NewGuid(), _hasher.HashToken(raw), ipHash, now, TimeSpan.FromDays(_auth.RefreshTokenDays));
        _db.RefreshTokens.Add(next);
        try
        {
            await _db.SaveChangesAsync(ct);
        }
        catch (DbUpdateConcurrencyException)
        {
            // Another request rotated this token at the same moment; the loser must sign in again or retry with the winner's token.
            throw InvalidRefresh();
        }

        var methods = next.AuthMethods.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var access = _tokens.IssueAccessToken(new AccessTokenClaims(user.Id, token.TenantId, membership.Role, user.PlatformRole, token.FamilyId, methods));
        return new SessionTokens(access.Token, access.ExpiresAt, raw, next.ExpiresAt, token.FamilyId);
    }

    public async Task LogoutAsync(string? refreshToken, CancellationToken ct)
    {
        var now = _clock.GetUtcNow();
        Guid? userId = null;
        Guid? familyId = null;
        Guid? tenantId = null;
        if (!string.IsNullOrWhiteSpace(refreshToken))
        {
            var hash = _hasher.HashToken(refreshToken);
            var token = await _db.RefreshTokens.SingleOrDefaultAsync(t => t.TokenHash == hash, ct);
            if (token is not null)
            {
                (userId, familyId, tenantId) = (token.UserId, token.FamilyId, token.TenantId);
            }
        }

        if (familyId is null && _ctx.UserId is not null && _ctx.SessionId is not null)
        {
            (userId, familyId, tenantId) = (_ctx.UserId, _ctx.SessionId, _ctx.TenantId);
        }

        if (userId is null || familyId is null)
        {
            return;
        }

        await RevokeFamilyAsync(userId.Value, familyId.Value, RefreshToken.ReasonLogout, now, ct);
        _audit.Record(AuditActions.Logout, "session", familyId.ToString(), tenantId: tenantId, actorUserId: userId);
        await _db.SaveChangesAsync(ct);
    }

    public async Task VerifyEmailAsync(string token, CancellationToken ct)
    {
        var now = _clock.GetUtcNow();
        var record = await FindUsableTokenAsync(token, UserTokenPurpose.EmailVerification, now, ct);
        var user = await _db.Users.SingleAsync(u => u.Id == record.UserId, ct);
        record.Consume(now);
        user.MarkEmailVerified(now);
        _audit.Record(AuditActions.EmailVerified, "user", user.Id.ToString(), tenantId: await HomeTenantAsync(user.Id, ct), actorUserId: user.Id);
        await _db.SaveChangesAsync(ct);
    }

    public async Task<AcceptedResponse> ResendVerificationAsync(string email, CancellationToken ct)
    {
        var user = await FindUserByEmailOrNullAsync(email, ct);
        if (user is not null && !user.IsEmailVerified && user.Status == UserStatus.Active)
        {
            var now = _clock.GetUtcNow();
            var token = CreateUserToken(user.Id, UserTokenPurpose.EmailVerification, TimeSpan.FromHours(_auth.EmailVerificationHours), now);
            await _db.SaveChangesAsync(ct);
            await _sessions.TrySendAsync(
                EmailTemplates.VerifyEmail(user.Email, user.DisplayName, Link($"/verify-email?token={token}"), _auth.EmailVerificationHours), ct);
        }

        return new AcceptedResponse(GenericAccepted);
    }

    public async Task<AcceptedResponse> ForgotPasswordAsync(string email, CancellationToken ct)
    {
        var user = await FindUserByEmailOrNullAsync(email, ct);
        if (user is not null && user.Status == UserStatus.Active)
        {
            var now = _clock.GetUtcNow();
            var token = CreateUserToken(user.Id, UserTokenPurpose.PasswordReset, TimeSpan.FromMinutes(_auth.PasswordResetMinutes), now);
            _audit.Record(AuditActions.PasswordResetRequested, "user", user.Id.ToString(), tenantId: await HomeTenantAsync(user.Id, ct), actorUserId: user.Id);
            await _db.SaveChangesAsync(ct);
            await _sessions.TrySendAsync(
                EmailTemplates.PasswordReset(user.Email, user.DisplayName, Link($"/reset-password?token={token}"), _auth.PasswordResetMinutes), ct);
        }

        return new AcceptedResponse(GenericAccepted);
    }

    public async Task ResetPasswordAsync(ResetPasswordRequest request, CancellationToken ct)
    {
        var now = _clock.GetUtcNow();
        var record = await FindUsableTokenAsync(request.Token, UserTokenPurpose.PasswordReset, now, ct);
        var user = await _db.Users.SingleAsync(u => u.Id == record.UserId, ct);
        EnsurePasswordPolicy(request.NewPassword, user.Email);

        user.ChangePassword(_passwords.Hash(request.NewPassword), now);
        user.MarkEmailVerified(now); // the reset link proves control of the mailbox
        var outstanding = await _db.UserTokens
            .Where(t => t.UserId == user.Id && t.Purpose == UserTokenPurpose.PasswordReset && t.ConsumedAt == null)
            .ToListAsync(ct);
        outstanding.ForEach(t => t.Consume(now));
        await RevokeAllSessionsAsync(user.Id, exceptFamily: null, RefreshToken.ReasonPasswordChanged, now, ct);
        _audit.Record(AuditActions.PasswordReset, "user", user.Id.ToString(), tenantId: await HomeTenantAsync(user.Id, ct), actorUserId: user.Id);
        await _db.SaveChangesAsync(ct);
        await _sessions.TrySendAsync(EmailTemplates.PasswordChanged(user.Email, user.DisplayName), ct);
    }

    public async Task ChangePasswordAsync(ChangePasswordRequest request, CancellationToken ct)
    {
        var userId = _ctx.RequireUserId();
        var now = _clock.GetUtcNow();
        var user = await _db.Users.SingleAsync(u => u.Id == userId, ct);
        if (_passwords.Verify(user.PasswordHash, request.CurrentPassword ?? string.Empty) == PasswordVerification.Failed)
        {
            await RegisterFailureAsync(user, now, "bad_current_password", ct);
            throw AppException.Validation("AUTH_INVALID_PASSWORD", "The current password is incorrect.");
        }

        EnsurePasswordPolicy(request.NewPassword, user.Email);
        user.ChangePassword(_passwords.Hash(request.NewPassword), now);
        await RevokeAllSessionsAsync(user.Id, exceptFamily: _ctx.SessionId, RefreshToken.ReasonPasswordChanged, now, ct);
        _audit.Record(AuditActions.PasswordChanged, "user", user.Id.ToString());
        await _db.SaveChangesAsync(ct);
        await _sessions.TrySendAsync(EmailTemplates.PasswordChanged(user.Email, user.DisplayName), ct);
    }

    public async Task<IReadOnlyList<SessionDto>> ListSessionsAsync(CancellationToken ct)
    {
        var userId = _ctx.RequireUserId();
        var now = _clock.GetUtcNow();
        var active = await _db.RefreshTokens
            .Where(t => t.UserId == userId && t.RevokedAt == null && t.ExpiresAt > now)
            .OrderByDescending(t => t.CreatedAt)
            .ToListAsync(ct);
        return active
            .GroupBy(t => t.FamilyId)
            .Select(g => g.First())
            .Select(t => new SessionDto(t.FamilyId, t.DeviceName, t.UserAgent, t.SessionStartedAt, t.CreatedAt, t.ExpiresAt, t.FamilyId == _ctx.SessionId))
            .ToList();
    }

    public async Task RevokeSessionAsync(Guid sessionId, CancellationToken ct)
    {
        var userId = _ctx.RequireUserId();
        var now = _clock.GetUtcNow();
        var revoked = await RevokeFamilyAsync(userId, sessionId, RefreshToken.ReasonSessionRevoked, now, ct);
        if (revoked == 0)
        {
            throw AppException.NotFound("SESSION_NOT_FOUND", "Session not found.");
        }

        _audit.Record(AuditActions.SessionRevoked, "session", sessionId.ToString());
        await _db.SaveChangesAsync(ct);
    }

    public async Task<MeResponse> GetMeAsync(CancellationToken ct)
    {
        var userId = _ctx.RequireUserId();
        var tenantId = _ctx.RequireTenantId();
        var user = await _db.Users.SingleAsync(u => u.Id == userId, ct);
        var membership = await _db.TenantUsers.Include(m => m.Tenant).SingleAsync(m => m.UserId == userId && m.TenantId == tenantId, ct);
        return new MeResponse(
            user.Id,
            user.Email,
            user.DisplayName,
            user.IsEmailVerified,
            user.MfaEnabled,
            user.PlatformRole.ToString(),
            tenantId,
            membership.Tenant!.Name,
            membership.Role.ToString(),
            membership.Tenant.Timezone,
            _ctx.AuthMethods);
    }

    internal async Task<TenantUser> FindDefaultMembershipAsync(Guid userId, CancellationToken ct)
    {
        // Sign-in runs before a tenant is known, so the tenant filter is bypassed deliberately and
        // the query is constrained to this user's own memberships.
        var membership = await _db.TenantUsers.IgnoreQueryFilters()
            .Include(m => m.Tenant)
            .Where(m => m.UserId == userId && m.Status == MembershipStatus.Active && m.Tenant!.Status == TenantStatus.Active)
            .OrderBy(m => m.CreatedAt)
            .FirstOrDefaultAsync(ct);
        return membership ?? throw AppException.Forbidden("AUTH_NO_ACTIVE_TENANT", "Your account is not a member of an active workspace.");
    }

    internal async Task RegisterFailureAsync(User user, DateTimeOffset now, string reason, CancellationToken ct)
    {
        var lockedOut = user.RegisterFailedSignIn(now, _auth.MaxFailedAttempts, TimeSpan.FromMinutes(_auth.LockoutMinutes));
        var tenantId = _ctx.TenantId ?? await HomeTenantAsync(user.Id, ct);
        _audit.Record(
            AuditActions.LoginFailed,
            "user",
            user.Id.ToString(),
            new Dictionary<string, string?> { ["reason"] = reason },
            tenantId: tenantId,
            actorUserId: user.Id);
        if (lockedOut)
        {
            _audit.Record(AuditActions.LoginLockedOut, "user", user.Id.ToString(), tenantId: tenantId, actorUserId: user.Id);
        }

        await _db.SaveChangesAsync(ct);
    }

    internal static AppException AccountLocked(User user, DateTimeOffset now) =>
        AppException.Locked(
            "AUTH_ACCOUNT_LOCKED",
            "Too many failed attempts. Try again later or reset your password.",
            (user.LockoutUntil ?? now) - now);

    /// <summary>The user's default workspace, so events from anonymous flows appear in the customer's own audit log.</summary>
    private async Task<Guid?> HomeTenantAsync(Guid userId, CancellationToken ct) =>
        await _db.TenantUsers.IgnoreQueryFilters()
            .Where(m => m.UserId == userId)
            .OrderBy(m => m.CreatedAt)
            .Select(m => (Guid?)m.TenantId)
            .FirstOrDefaultAsync(ct);

    private async Task<int> RevokeFamilyAsync(Guid userId, Guid familyId, string reason, DateTimeOffset now, CancellationToken ct)
    {
        var tokens = await _db.RefreshTokens.Where(t => t.UserId == userId && t.FamilyId == familyId && t.RevokedAt == null).ToListAsync(ct);
        tokens.ForEach(t => t.Revoke(now, reason));
        return tokens.Count;
    }

    private async Task RevokeAllSessionsAsync(Guid userId, Guid? exceptFamily, string reason, DateTimeOffset now, CancellationToken ct)
    {
        var tokens = await _db.RefreshTokens.Where(t => t.UserId == userId && t.RevokedAt == null && t.FamilyId != exceptFamily).ToListAsync(ct);
        tokens.ForEach(t => t.Revoke(now, reason));
    }

    private async Task<User?> FindUserByEmailOrNullAsync(string email, CancellationToken ct)
    {
        try
        {
            var normalized = User.NormalizeEmail(email);
            return await _db.Users.SingleOrDefaultAsync(u => u.Email == normalized, ct);
        }
        catch (DomainException)
        {
            return null;
        }
    }

    private async Task<UserToken> FindUsableTokenAsync(string token, UserTokenPurpose purpose, DateTimeOffset now, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(token))
        {
            throw TokenInvalid();
        }

        var hash = _hasher.HashToken(token.Trim());
        var record = await _db.UserTokens.SingleOrDefaultAsync(t => t.TokenHash == hash && t.Purpose == purpose, ct);
        return record is not null && record.IsUsable(now) ? record : throw TokenInvalid();
    }

    private string CreateUserToken(Guid userId, UserTokenPurpose purpose, TimeSpan lifetime, DateTimeOffset now)
    {
        var raw = SecureTokens.NewUrlToken();
        _db.UserTokens.Add(new UserToken(Guid.NewGuid(), userId, purpose, _hasher.HashToken(raw), now, lifetime));
        return raw;
    }

    private string Link(string pathAndQuery) => _frontend.BaseUrl.TrimEnd('/') + pathAndQuery;

    private static string NormalizeEmailOrThrow(string email)
    {
        try
        {
            return User.NormalizeEmail(email);
        }
        catch (DomainException ex)
        {
            throw AppException.Validation(ex.Code, ex.Message);
        }
    }

    internal static void EnsurePasswordPolicy(string? password, string email)
    {
        var errors = PasswordPolicy.Validate(password, email);
        if (errors.Count > 0)
        {
            throw AppException.Validation(
                "VALIDATION_PASSWORD_POLICY",
                errors[0],
                new Dictionary<string, string[]> { ["password"] = [.. errors] });
        }
    }

    private static AppException InvalidCredentials() =>
        AppException.Unauthorized("AUTH_INVALID_CREDENTIALS", "The e-mail or password is incorrect.");

    private static AppException InvalidRefresh() =>
        AppException.Unauthorized("AUTH_INVALID_REFRESH_TOKEN", "Your session has ended. Please sign in again.");

    private static AppException TokenInvalid() =>
        AppException.Validation("AUTH_TOKEN_INVALID", "This link is invalid or has expired.");
}
