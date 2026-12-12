CREATE TABLE IF NOT EXISTS __ef_migrations_history (
    migration_id character varying(150) NOT NULL,
    product_version character varying(32) NOT NULL,
    CONSTRAINT pk___ef_migrations_history PRIMARY KEY (migration_id)
);

START TRANSACTION;


DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM __ef_migrations_history WHERE "migration_id" = '20261212181738_InitialIdentityTenancyLicensing') THEN
    CREATE TABLE audit_events (
        id uuid NOT NULL,
        tenant_id uuid,
        actor_user_id uuid,
        action character varying(100) NOT NULL,
        resource_type character varying(50) NOT NULL,
        resource_id character varying(100),
        correlation_id character varying(100) NOT NULL,
        ip_hash character varying(64),
        metadata_json jsonb NOT NULL,
        created_at timestamp with time zone NOT NULL,
        CONSTRAINT pk_audit_events PRIMARY KEY (id)
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM __ef_migrations_history WHERE "migration_id" = '20261212181738_InitialIdentityTenancyLicensing') THEN
    CREATE TABLE plans (
        id uuid NOT NULL,
        code character varying(50) NOT NULL,
        name character varying(100) NOT NULL,
        billing_period character varying(32) NOT NULL,
        price numeric(18,2) NOT NULL,
        currency character(3) NOT NULL,
        tax_rate_percent numeric(5,2) NOT NULL,
        price_includes_tax boolean NOT NULL,
        feature_json jsonb NOT NULL,
        limits_json jsonb NOT NULL,
        active boolean NOT NULL,
        created_at timestamp with time zone NOT NULL,
        updated_at timestamp with time zone NOT NULL,
        CONSTRAINT pk_plans PRIMARY KEY (id)
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM __ef_migrations_history WHERE "migration_id" = '20261212181738_InitialIdentityTenancyLicensing') THEN
    CREATE TABLE tenants (
        id uuid NOT NULL,
        name character varying(200) NOT NULL,
        tenant_type character varying(32) NOT NULL,
        deployment_mode character varying(32) NOT NULL,
        status character varying(32) NOT NULL,
        timezone character varying(64) NOT NULL,
        created_at timestamp with time zone NOT NULL,
        updated_at timestamp with time zone NOT NULL,
        CONSTRAINT pk_tenants PRIMARY KEY (id)
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM __ef_migrations_history WHERE "migration_id" = '20261212181738_InitialIdentityTenancyLicensing') THEN
    CREATE TABLE users (
        id uuid NOT NULL,
        email character varying(254) NOT NULL,
        password_hash character varying(256) NOT NULL,
        display_name character varying(100) NOT NULL,
        email_verified_at timestamp with time zone,
        mfa_enabled boolean NOT NULL,
        mfa_secret_ciphertext bytea,
        mfa_secret_nonce bytea,
        mfa_secret_tag bytea,
        mfa_secret_key_version character varying(32),
        mfa_pending_secret_ciphertext bytea,
        mfa_pending_secret_nonce bytea,
        mfa_pending_secret_tag bytea,
        mfa_pending_secret_key_version character varying(32),
        mfa_last_used_step bigint,
        platform_role character varying(32) NOT NULL,
        status character varying(32) NOT NULL,
        failed_login_count integer NOT NULL,
        lockout_until timestamp with time zone,
        password_changed_at timestamp with time zone NOT NULL,
        created_at timestamp with time zone NOT NULL,
        updated_at timestamp with time zone NOT NULL,
        CONSTRAINT pk_users PRIMARY KEY (id)
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM __ef_migrations_history WHERE "migration_id" = '20261212181738_InitialIdentityTenancyLicensing') THEN
    CREATE TABLE licences (
        id uuid NOT NULL,
        tenant_id uuid NOT NULL,
        plan_id uuid NOT NULL,
        licence_key_hash character varying(64) NOT NULL,
        key_hint character varying(8) NOT NULL,
        status character varying(32) NOT NULL,
        is_trial boolean NOT NULL,
        starts_at timestamp with time zone NOT NULL,
        expires_at timestamp with time zone,
        grace_until timestamp with time zone,
        max_devices integer NOT NULL,
        status_reason character varying(500),
        created_at timestamp with time zone NOT NULL,
        updated_at timestamp with time zone NOT NULL,
        CONSTRAINT pk_licences PRIMARY KEY (id),
        CONSTRAINT fk_licences_plans_plan_id FOREIGN KEY (plan_id) REFERENCES plans (id) ON DELETE RESTRICT,
        CONSTRAINT fk_licences_tenants_tenant_id FOREIGN KEY (tenant_id) REFERENCES tenants (id) ON DELETE RESTRICT
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM __ef_migrations_history WHERE "migration_id" = '20261212181738_InitialIdentityTenancyLicensing') THEN
    CREATE TABLE mfa_recovery_codes (
        id uuid NOT NULL,
        user_id uuid NOT NULL,
        code_hash character varying(64) NOT NULL,
        created_at timestamp with time zone NOT NULL,
        used_at timestamp with time zone,
        CONSTRAINT pk_mfa_recovery_codes PRIMARY KEY (id),
        CONSTRAINT fk_mfa_recovery_codes_users_user_id FOREIGN KEY (user_id) REFERENCES users (id) ON DELETE CASCADE
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM __ef_migrations_history WHERE "migration_id" = '20261212181738_InitialIdentityTenancyLicensing') THEN
    CREATE TABLE refresh_tokens (
        id uuid NOT NULL,
        user_id uuid NOT NULL,
        tenant_id uuid NOT NULL,
        family_id uuid NOT NULL,
        token_hash character varying(64) NOT NULL,
        device_id character varying(100) NOT NULL,
        device_name character varying(100),
        user_agent character varying(300),
        ip_hash character varying(64),
        auth_methods character varying(64) NOT NULL,
        session_started_at timestamp with time zone NOT NULL,
        created_at timestamp with time zone NOT NULL,
        expires_at timestamp with time zone NOT NULL,
        revoked_at timestamp with time zone,
        revoked_reason character varying(32),
        replaced_by_token_id uuid,
        CONSTRAINT pk_refresh_tokens PRIMARY KEY (id),
        CONSTRAINT fk_refresh_tokens_tenants_tenant_id FOREIGN KEY (tenant_id) REFERENCES tenants (id) ON DELETE CASCADE,
        CONSTRAINT fk_refresh_tokens_users_user_id FOREIGN KEY (user_id) REFERENCES users (id) ON DELETE CASCADE
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM __ef_migrations_history WHERE "migration_id" = '20261212181738_InitialIdentityTenancyLicensing') THEN
    CREATE TABLE tenant_users (
        tenant_id uuid NOT NULL,
        user_id uuid NOT NULL,
        role character varying(32) NOT NULL,
        status character varying(32) NOT NULL,
        created_at timestamp with time zone NOT NULL,
        CONSTRAINT pk_tenant_users PRIMARY KEY (tenant_id, user_id),
        CONSTRAINT fk_tenant_users_tenants_tenant_id FOREIGN KEY (tenant_id) REFERENCES tenants (id) ON DELETE CASCADE,
        CONSTRAINT fk_tenant_users_users_user_id FOREIGN KEY (user_id) REFERENCES users (id) ON DELETE CASCADE
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM __ef_migrations_history WHERE "migration_id" = '20261212181738_InitialIdentityTenancyLicensing') THEN
    CREATE TABLE user_tokens (
        id uuid NOT NULL,
        user_id uuid NOT NULL,
        purpose character varying(32) NOT NULL,
        token_hash character varying(64) NOT NULL,
        created_at timestamp with time zone NOT NULL,
        expires_at timestamp with time zone NOT NULL,
        consumed_at timestamp with time zone,
        CONSTRAINT pk_user_tokens PRIMARY KEY (id),
        CONSTRAINT fk_user_tokens_users_user_id FOREIGN KEY (user_id) REFERENCES users (id) ON DELETE CASCADE
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM __ef_migrations_history WHERE "migration_id" = '20261212181738_InitialIdentityTenancyLicensing') THEN
    CREATE TABLE licence_activations (
        id uuid NOT NULL,
        licence_id uuid NOT NULL,
        device_fingerprint_hash character varying(64) NOT NULL,
        device_name character varying(100) NOT NULL,
        activated_at timestamp with time zone NOT NULL,
        last_seen_at timestamp with time zone NOT NULL,
        deactivated_at timestamp with time zone,
        CONSTRAINT pk_licence_activations PRIMARY KEY (id),
        CONSTRAINT fk_licence_activations_licences_licence_id FOREIGN KEY (licence_id) REFERENCES licences (id) ON DELETE CASCADE
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM __ef_migrations_history WHERE "migration_id" = '20261212181738_InitialIdentityTenancyLicensing') THEN
    CREATE INDEX ix_audit_events_action ON audit_events (action);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM __ef_migrations_history WHERE "migration_id" = '20261212181738_InitialIdentityTenancyLicensing') THEN
    CREATE INDEX ix_audit_events_created_at ON audit_events (created_at);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM __ef_migrations_history WHERE "migration_id" = '20261212181738_InitialIdentityTenancyLicensing') THEN
    CREATE INDEX ix_audit_events_tenant_id_created_at ON audit_events (tenant_id, created_at);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM __ef_migrations_history WHERE "migration_id" = '20261212181738_InitialIdentityTenancyLicensing') THEN
    CREATE UNIQUE INDEX ix_licence_activations_licence_id_device_fingerprint_hash ON licence_activations (licence_id, device_fingerprint_hash) WHERE deactivated_at IS NULL;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM __ef_migrations_history WHERE "migration_id" = '20261212181738_InitialIdentityTenancyLicensing') THEN
    CREATE UNIQUE INDEX ix_licences_licence_key_hash ON licences (licence_key_hash);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM __ef_migrations_history WHERE "migration_id" = '20261212181738_InitialIdentityTenancyLicensing') THEN
    CREATE INDEX ix_licences_plan_id ON licences (plan_id);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM __ef_migrations_history WHERE "migration_id" = '20261212181738_InitialIdentityTenancyLicensing') THEN
    CREATE INDEX ix_licences_tenant_id_status ON licences (tenant_id, status);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM __ef_migrations_history WHERE "migration_id" = '20261212181738_InitialIdentityTenancyLicensing') THEN
    CREATE UNIQUE INDEX ix_mfa_recovery_codes_user_id_code_hash ON mfa_recovery_codes (user_id, code_hash);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM __ef_migrations_history WHERE "migration_id" = '20261212181738_InitialIdentityTenancyLicensing') THEN
    CREATE UNIQUE INDEX ix_plans_code ON plans (code);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM __ef_migrations_history WHERE "migration_id" = '20261212181738_InitialIdentityTenancyLicensing') THEN
    CREATE INDEX ix_refresh_tokens_expires_at ON refresh_tokens (expires_at);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM __ef_migrations_history WHERE "migration_id" = '20261212181738_InitialIdentityTenancyLicensing') THEN
    CREATE INDEX ix_refresh_tokens_tenant_id ON refresh_tokens (tenant_id);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM __ef_migrations_history WHERE "migration_id" = '20261212181738_InitialIdentityTenancyLicensing') THEN
    CREATE UNIQUE INDEX ix_refresh_tokens_token_hash ON refresh_tokens (token_hash);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM __ef_migrations_history WHERE "migration_id" = '20261212181738_InitialIdentityTenancyLicensing') THEN
    CREATE INDEX ix_refresh_tokens_user_id_family_id ON refresh_tokens (user_id, family_id);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM __ef_migrations_history WHERE "migration_id" = '20261212181738_InitialIdentityTenancyLicensing') THEN
    CREATE INDEX ix_tenant_users_user_id ON tenant_users (user_id);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM __ef_migrations_history WHERE "migration_id" = '20261212181738_InitialIdentityTenancyLicensing') THEN
    CREATE INDEX ix_tenants_created_at ON tenants (created_at);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM __ef_migrations_history WHERE "migration_id" = '20261212181738_InitialIdentityTenancyLicensing') THEN
    CREATE UNIQUE INDEX ix_user_tokens_token_hash ON user_tokens (token_hash);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM __ef_migrations_history WHERE "migration_id" = '20261212181738_InitialIdentityTenancyLicensing') THEN
    CREATE INDEX ix_user_tokens_user_id_purpose ON user_tokens (user_id, purpose);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM __ef_migrations_history WHERE "migration_id" = '20261212181738_InitialIdentityTenancyLicensing') THEN
    CREATE UNIQUE INDEX ix_users_email ON users (email);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM __ef_migrations_history WHERE "migration_id" = '20261212181738_InitialIdentityTenancyLicensing') THEN
    INSERT INTO __ef_migrations_history (migration_id, product_version)
    VALUES ('20261212181738_InitialIdentityTenancyLicensing', '8.0.34');
    END IF;
END $EF$;
COMMIT;

