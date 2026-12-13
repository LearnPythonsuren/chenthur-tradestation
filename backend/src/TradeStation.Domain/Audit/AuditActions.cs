namespace TradeStation.Domain.Audit;

/// <summary>Stable audit action names. Treat as a public contract: never rename, only add.</summary>
public static class AuditActions
{
    public const string Register = "auth.register";
    public const string RegisterDuplicate = "auth.register.duplicate_email";
    public const string LoginSucceeded = "auth.login.succeeded";
    public const string LoginFailed = "auth.login.failed";
    public const string LoginLockedOut = "auth.login.locked_out";
    public const string LoginNewDevice = "auth.login.new_device";
    public const string LoginBlockedUnverified = "auth.login.blocked_unverified";
    public const string Logout = "auth.logout";
    public const string RefreshReuseDetected = "auth.refresh.reuse_detected";
    public const string SessionRevoked = "auth.session.revoked";
    public const string EmailVerified = "auth.email.verified";
    public const string PasswordResetRequested = "auth.password.reset_requested";
    public const string PasswordReset = "auth.password.reset";
    public const string PasswordChanged = "auth.password.changed";
    public const string MfaEnrollmentStarted = "auth.mfa.enrollment_started";
    public const string MfaEnabled = "auth.mfa.enabled";
    public const string MfaDisabled = "auth.mfa.disabled";
    public const string MfaFailed = "auth.mfa.failed";
    public const string MfaRecoveryCodeUsed = "auth.mfa.recovery_code_used";

    public const string TenantUpdated = "tenant.updated";

    public const string LicenceIssued = "licence.issued";
    public const string LicenceStatusChanged = "licence.status_changed";
    public const string LicenceSuspended = "licence.suspended";
    public const string LicenceReinstated = "licence.reinstated";
    public const string LicenceRevoked = "licence.revoked";
    public const string LicenceExtended = "licence.extended";
    public const string LicenceDeviceActivated = "licence.device.activated";
    public const string LicenceDeviceDeactivated = "licence.device.deactivated";
    public const string LicenceDeviceLimitReached = "licence.device.limit_reached";

    public const string PlanCreated = "plan.created";
    public const string PlanUpdated = "plan.updated";

    public const string PlatformRoleGranted = "admin.platform_role.granted";

    public const string ProviderConnectionCreated = "provider_connection.created";
    public const string ProviderConnectionUpdated = "provider_connection.updated";
    public const string ProviderConnectionCredentialsReplaced = "provider_connection.credentials_replaced";
    public const string ProviderConnectionTested = "provider_connection.tested";
    public const string ProviderConnectionConnectRequested = "provider_connection.connect_requested";
    public const string ProviderConnectionDisconnectRequested = "provider_connection.disconnect_requested";
    public const string ProviderConnectionDeleted = "provider_connection.deleted";
    public const string ProviderConnectionLimitReached = "provider_connection.limit_reached";

    // Written by the market-data worker (no user actor).
    public const string ProviderSessionOpened = "provider_session.opened";
    public const string ProviderSessionLost = "provider_session.lost";
    public const string ProviderSessionFailed = "provider_session.failed";
    public const string ProviderSessionClosed = "provider_session.closed";

    public const string SecretsRewrapped = "secrets.rewrapped";
}
