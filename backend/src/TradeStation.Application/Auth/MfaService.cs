using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using TradeStation.Application.Abstractions;
using TradeStation.Application.Common;
using TradeStation.Application.Security;
using TradeStation.Contracts.Auth;
using TradeStation.Domain.Audit;
using TradeStation.Domain.Common;
using TradeStation.Domain.Identity;

namespace TradeStation.Application.Auth;

/// <summary>TOTP enrolment, second-factor sign-in and recovery codes.</summary>
public sealed class MfaService(
    IAppDbContext db,
    ISecretProtector protector,
    IPasswordHasher passwords,
    ITokenIssuer tokens,
    ISecureHasher hasher,
    IAuditLog audit,
    IRequestContext ctx,
    TimeProvider clock,
    IOptions<AuthOptions> options,
    AuthService auth,
    SessionIssuer sessions)
{
    public async Task<MfaEnrollResponse> BeginEnrollmentAsync(CancellationToken ct)
    {
        var user = await CurrentUserAsync(ct);
        var now = clock.GetUtcNow();
        var secret = SecureTokens.NewTotpSecret();
        try
        {
            user.BeginMfaEnrollment(protector.Protect(secret, AssociatedData(user.Id)), now);
        }
        catch (DomainException ex)
        {
            throw AppException.Conflict(ex.Code, ex.Message);
        }

        audit.Record(AuditActions.MfaEnrollmentStarted, "user", user.Id.ToString());
        await db.SaveChangesAsync(ct);
        return new MfaEnrollResponse(Base32.Encode(secret), Totp.BuildOtpAuthUri(options.Value.MfaIssuer, user.Email, secret));
    }

    public async Task<MfaConfirmResponse> ConfirmEnrollmentAsync(string code, CancellationToken ct)
    {
        var user = await CurrentUserAsync(ct);
        var now = clock.GetUtcNow();
        if (user.MfaPendingSecret is null)
        {
            throw AppException.Conflict("MFA_NOT_ENROLLING", "Start MFA enrolment first.");
        }

        var secret = protector.Unprotect(user.MfaPendingSecret, AssociatedData(user.Id));
        var step = Totp.Verify(secret, code, now) ?? throw AppException.Validation("MFA_INVALID_CODE", "The code is not valid. Check your device clock and try again.");
        user.CompleteMfaEnrollment(step, now);

        var existingCodes = await db.MfaRecoveryCodes.Where(c => c.UserId == user.Id).ToListAsync(ct);
        db.MfaRecoveryCodes.RemoveRange(existingCodes);
        var recoveryCodes = Enumerable.Range(0, options.Value.RecoveryCodeCount).Select(_ => SecureTokens.NewRecoveryCode()).ToList();
        foreach (var rc in recoveryCodes)
        {
            db.MfaRecoveryCodes.Add(new MfaRecoveryCode(Guid.NewGuid(), user.Id, HashRecoveryCode(rc), now));
        }

        audit.Record(AuditActions.MfaEnabled, "user", user.Id.ToString());
        await db.SaveChangesAsync(ct);
        return new MfaConfirmResponse(recoveryCodes);
    }

    /// <summary>Completes a password sign-in with a TOTP code or a one-time recovery code.</summary>
    public async Task<SessionTokens> VerifyLoginAsync(MfaVerifyRequest request, CancellationToken ct)
    {
        var challenge = await tokens.ValidateMfaChallengeAsync(request.ChallengeToken)
            ?? throw AppException.Unauthorized("AUTH_MFA_CHALLENGE_INVALID", "The sign-in attempt has expired. Please sign in again.");
        var now = clock.GetUtcNow();
        var user = await db.Users.SingleOrDefaultAsync(u => u.Id == challenge.UserId, ct)
            ?? throw AppException.Unauthorized("AUTH_MFA_CHALLENGE_INVALID", "The sign-in attempt has expired. Please sign in again.");

        if (user.IsLockedOut(now))
        {
            throw AuthService.AccountLocked(user, now);
        }

        if (!user.MfaEnabled || user.MfaSecret is null || user.Status != UserStatus.Active)
        {
            throw AppException.Unauthorized("AUTH_MFA_CHALLENGE_INVALID", "The sign-in attempt has expired. Please sign in again.");
        }

        var methods = new List<string> { "pwd", "mfa" };
        var ok = false;
        if (!string.IsNullOrWhiteSpace(request.Code))
        {
            var secret = protector.Unprotect(user.MfaSecret, AssociatedData(user.Id));
            if (Totp.Verify(secret, request.Code, now) is { } step && (user.MfaLastUsedStep is null || step > user.MfaLastUsedStep))
            {
                user.AcceptMfaStep(step, now);
                ok = true;
            }
        }
        else if (!string.IsNullOrWhiteSpace(request.RecoveryCode))
        {
            var hash = HashRecoveryCode(request.RecoveryCode);
            var match = await db.MfaRecoveryCodes.SingleOrDefaultAsync(c => c.UserId == user.Id && c.CodeHash == hash && c.UsedAt == null, ct);
            if (match is not null)
            {
                match.MarkUsed(now);
                methods.Add("recovery");
                audit.Record(AuditActions.MfaRecoveryCodeUsed, "user", user.Id.ToString(), tenantId: challenge.TenantId, actorUserId: user.Id);
                ok = true;
            }
        }

        if (!ok)
        {
            audit.Record(AuditActions.MfaFailed, "user", user.Id.ToString(), tenantId: challenge.TenantId, actorUserId: user.Id);
            await auth.RegisterFailureAsync(user, now, "bad_mfa_code", ct);
            throw AppException.Unauthorized("AUTH_MFA_INVALID", "The verification code is not valid.");
        }

        var membership = await auth.FindDefaultMembershipAsync(user.Id, ct);
        return await sessions.StartSessionAsync(user, membership, new DeviceInfo(string.IsNullOrEmpty(challenge.DeviceId) ? null : challenge.DeviceId, challenge.DeviceName), methods, ct);
    }

    public async Task DisableAsync(MfaDisableRequest request, CancellationToken ct)
    {
        var user = await CurrentUserAsync(ct);
        var now = clock.GetUtcNow();
        if (!user.MfaEnabled || user.MfaSecret is null)
        {
            throw AppException.Conflict("MFA_NOT_ENABLED", "Multi-factor authentication is not enabled.");
        }

        var passwordOk = passwords.Verify(user.PasswordHash, request.Password ?? string.Empty) != PasswordVerification.Failed;
        var secret = protector.Unprotect(user.MfaSecret, AssociatedData(user.Id));
        var codeOk = Totp.Verify(secret, request.Code, now) is { } step && (user.MfaLastUsedStep is null || step > user.MfaLastUsedStep);
        if (!passwordOk || !codeOk)
        {
            audit.Record(AuditActions.MfaFailed, "user", user.Id.ToString());
            await auth.RegisterFailureAsync(user, now, "bad_mfa_disable", ct);
            throw AppException.Validation("MFA_INVALID_CODE", "The password or verification code is not valid.");
        }

        user.DisableMfa(now);
        db.MfaRecoveryCodes.RemoveRange(await db.MfaRecoveryCodes.Where(c => c.UserId == user.Id).ToListAsync(ct));
        audit.Record(AuditActions.MfaDisabled, "user", user.Id.ToString());
        await db.SaveChangesAsync(ct);
    }

    internal static string AssociatedData(Guid userId) => $"user:{userId:N}:mfa-totp";

    private string HashRecoveryCode(string code) =>
        hasher.HashToken("recovery:" + SecureTokens.NormalizeRecoveryCode(code));

    private async Task<User> CurrentUserAsync(CancellationToken ct)
    {
        var userId = ctx.RequireUserId();
        return await db.Users.SingleAsync(u => u.Id == userId, ct);
    }
}
