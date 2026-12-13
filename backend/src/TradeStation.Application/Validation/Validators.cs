using FluentValidation;
using TradeStation.Application.Security;
using TradeStation.Contracts.Admin;
using TradeStation.Contracts.Auth;
using TradeStation.Contracts.Licensing;
using TradeStation.Contracts.Tenancy;

namespace TradeStation.Application.Validation;

// Shape validation only (required, lengths, formats). Business rules live in the domain and use cases.

public sealed class RegisterRequestValidator : AbstractValidator<RegisterRequest>
{
    public RegisterRequestValidator()
    {
        RuleFor(x => x.Email).NotEmpty().MaximumLength(254).EmailAddress();
        RuleFor(x => x.Password).NotEmpty().MinimumLength(PasswordPolicy.MinLength).MaximumLength(PasswordPolicy.MaxLength);
        RuleFor(x => x.DisplayName).NotEmpty().MaximumLength(100);
        RuleFor(x => x.TenantName).MaximumLength(200);
        RuleFor(x => x.Timezone).MaximumLength(64);
    }
}

public sealed class LoginRequestValidator : AbstractValidator<LoginRequest>
{
    public LoginRequestValidator()
    {
        RuleFor(x => x.Email).NotEmpty().MaximumLength(254);
        RuleFor(x => x.Password).NotEmpty().MaximumLength(PasswordPolicy.MaxLength);
        RuleFor(x => x.DeviceId).MaximumLength(100);
        RuleFor(x => x.DeviceName).MaximumLength(100);
        RuleFor(x => x.TokenDelivery).Must(BeValidDelivery).WithMessage("tokenDelivery must be 'cookie' or 'body'.");
    }

    internal static bool BeValidDelivery(string? v) => v is null or TokenDelivery.Cookie or TokenDelivery.Body;
}

public sealed class RefreshRequestValidator : AbstractValidator<RefreshRequest>
{
    public RefreshRequestValidator()
    {
        RuleFor(x => x.RefreshToken).MaximumLength(200);
        RuleFor(x => x.TokenDelivery).Must(LoginRequestValidator.BeValidDelivery).WithMessage("tokenDelivery must be 'cookie' or 'body'.");
    }
}

public sealed class VerifyEmailRequestValidator : AbstractValidator<VerifyEmailRequest>
{
    public VerifyEmailRequestValidator() => RuleFor(x => x.Token).NotEmpty().MaximumLength(200);
}

public sealed class ResendVerificationRequestValidator : AbstractValidator<ResendVerificationRequest>
{
    public ResendVerificationRequestValidator() => RuleFor(x => x.Email).NotEmpty().MaximumLength(254);
}

public sealed class ForgotPasswordRequestValidator : AbstractValidator<ForgotPasswordRequest>
{
    public ForgotPasswordRequestValidator() => RuleFor(x => x.Email).NotEmpty().MaximumLength(254);
}

public sealed class ResetPasswordRequestValidator : AbstractValidator<ResetPasswordRequest>
{
    public ResetPasswordRequestValidator()
    {
        RuleFor(x => x.Token).NotEmpty().MaximumLength(200);
        RuleFor(x => x.NewPassword).NotEmpty().MaximumLength(PasswordPolicy.MaxLength);
    }
}

public sealed class ChangePasswordRequestValidator : AbstractValidator<ChangePasswordRequest>
{
    public ChangePasswordRequestValidator()
    {
        RuleFor(x => x.CurrentPassword).NotEmpty().MaximumLength(PasswordPolicy.MaxLength);
        RuleFor(x => x.NewPassword).NotEmpty().MaximumLength(PasswordPolicy.MaxLength);
    }
}

public sealed class MfaConfirmRequestValidator : AbstractValidator<MfaConfirmRequest>
{
    public MfaConfirmRequestValidator() => RuleFor(x => x.Code).NotEmpty().MaximumLength(10);
}

public sealed class MfaVerifyRequestValidator : AbstractValidator<MfaVerifyRequest>
{
    public MfaVerifyRequestValidator()
    {
        RuleFor(x => x.ChallengeToken).NotEmpty().MaximumLength(2000);
        RuleFor(x => x.Code).MaximumLength(10);
        RuleFor(x => x.RecoveryCode).MaximumLength(20);
        RuleFor(x => x).Must(x => !string.IsNullOrWhiteSpace(x.Code) ^ !string.IsNullOrWhiteSpace(x.RecoveryCode))
            .WithName("code").WithMessage("Provide either a verification code or a recovery code.");
        RuleFor(x => x.TokenDelivery).Must(LoginRequestValidator.BeValidDelivery).WithMessage("tokenDelivery must be 'cookie' or 'body'.");
    }
}

public sealed class MfaDisableRequestValidator : AbstractValidator<MfaDisableRequest>
{
    public MfaDisableRequestValidator()
    {
        RuleFor(x => x.Password).NotEmpty().MaximumLength(PasswordPolicy.MaxLength);
        RuleFor(x => x.Code).NotEmpty().MaximumLength(10);
    }
}

public sealed class UpdateTenantRequestValidator : AbstractValidator<UpdateTenantRequest>
{
    public UpdateTenantRequestValidator()
    {
        RuleFor(x => x.Name).MaximumLength(200).Must(n => n is null || n.Trim().Length > 0).WithMessage("Name cannot be blank.");
        RuleFor(x => x.Timezone).MaximumLength(64);
    }
}

public sealed class ActivateDeviceRequestValidator : AbstractValidator<ActivateDeviceRequest>
{
    public ActivateDeviceRequestValidator()
    {
        RuleFor(x => x.DeviceFingerprint).NotEmpty().MinimumLength(16).MaximumLength(256);
        RuleFor(x => x.DeviceName).NotEmpty().MaximumLength(100);
        RuleFor(x => x.LicenceKey).MaximumLength(64);
    }
}

public sealed class LicenceHeartbeatRequestValidator : AbstractValidator<LicenceHeartbeatRequest>
{
    public LicenceHeartbeatRequestValidator()
    {
        RuleFor(x => x.LicenceToken).NotEmpty().MaximumLength(8000);
        RuleFor(x => x.DeviceFingerprint).NotEmpty().MinimumLength(16).MaximumLength(256);
    }
}

public sealed class UpsertPlanRequestValidator : AbstractValidator<UpsertPlanRequest>
{
    public UpsertPlanRequestValidator()
    {
        RuleFor(x => x.Code).NotEmpty().MaximumLength(50).Matches("^[A-Za-z0-9_]+$");
        RuleFor(x => x.Name).NotEmpty().MaximumLength(100);
        RuleFor(x => x.BillingPeriod).NotEmpty();
        RuleFor(x => x.Price).GreaterThanOrEqualTo(0).PrecisionScale(18, 2, ignoreTrailingZeros: true);
        RuleFor(x => x.Currency).NotEmpty().Length(3);
        RuleFor(x => x.TaxRatePercent).InclusiveBetween(0, 100);
        RuleFor(x => x.Features).NotNull();
        RuleFor(x => x.Limits).NotNull();
    }
}

public sealed class IssueLicenceRequestValidator : AbstractValidator<IssueLicenceRequest>
{
    public IssueLicenceRequestValidator()
    {
        RuleFor(x => x.TenantId).NotEmpty();
        RuleFor(x => x.PlanCode).NotEmpty().MaximumLength(50);
        RuleFor(x => x.GraceDays).InclusiveBetween(0, 365);
        RuleFor(x => x.MaxDevices).InclusiveBetween(0, 1000);
        RuleFor(x => x).Must(x => x.ExpiresAt is null || x.StartsAt is null || x.ExpiresAt > x.StartsAt)
            .WithName("expiresAt").WithMessage("Expiry must be after the start date.");
    }
}

public sealed class LicenceReasonRequestValidator : AbstractValidator<LicenceReasonRequest>
{
    public LicenceReasonRequestValidator() => RuleFor(x => x.Reason).NotEmpty().MaximumLength(500);
}

public sealed class ExtendLicenceRequestValidator : AbstractValidator<ExtendLicenceRequest>
{
    public ExtendLicenceRequestValidator() => RuleFor(x => x.GraceDays).InclusiveBetween(0, 365);
}
