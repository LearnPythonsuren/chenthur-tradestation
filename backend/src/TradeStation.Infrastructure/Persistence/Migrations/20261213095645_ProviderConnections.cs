using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace TradeStation.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class ProviderConnections : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "providers",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    code = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false),
                    display_name = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    provider_type = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    availability = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    is_synthetic = table.Column<bool>(type: "boolean", nullable: false),
                    documentation_url = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    enabled = table.Column<bool>(type: "boolean", nullable: false),
                    config_schema = table.Column<string>(type: "jsonb", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_providers", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "provider_connections",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    provider_id = table.Column<Guid>(type: "uuid", nullable: false),
                    provider_code = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false),
                    display_name = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    environment = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    status = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    desired_state = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    settings_json = table.Column<string>(type: "jsonb", nullable: false),
                    credential_ciphertext = table.Column<byte[]>(type: "bytea", nullable: false),
                    credential_nonce = table.Column<byte[]>(type: "bytea", nullable: false),
                    credential_tag = table.Column<byte[]>(type: "bytea", nullable: false),
                    credential_key_version = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    credential_hints_json = table.Column<string>(type: "jsonb", nullable: false),
                    credentials_updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    selected_segments_json = table.Column<string>(type: "jsonb", nullable: false),
                    capabilities_json = table.Column<string>(type: "jsonb", nullable: true),
                    last_tested_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    last_test_succeeded = table.Column<bool>(type: "boolean", nullable: true),
                    last_test_error_code = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    last_test_message = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: true),
                    last_test_latency_ms = table.Column<int>(type: "integer", nullable: true),
                    last_connected_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    last_disconnected_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    last_heartbeat_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    last_error_code = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    last_error_message = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: true),
                    last_error_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    reconnect_attempts = table.Column<int>(type: "integer", nullable: false),
                    next_retry_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    events_received = table.Column<long>(type: "bigint", nullable: false),
                    last_event_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    rate_limit_json = table.Column<string>(type: "jsonb", nullable: true),
                    session_owner = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    lease_expires_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_provider_connections", x => x.id);
                    table.ForeignKey(
                        name: "fk_provider_connections_providers_provider_id",
                        column: x => x.provider_id,
                        principalTable: "providers",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_provider_connections_tenants_tenant_id",
                        column: x => x.tenant_id,
                        principalTable: "tenants",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "provider_entitlements",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    provider_connection_id = table.Column<Guid>(type: "uuid", nullable: false),
                    exchange_code = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    segment_code = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    data_type = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    status = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    valid_from = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    valid_to = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    source = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    verified_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_provider_entitlements", x => x.id);
                    table.ForeignKey(
                        name: "fk_provider_entitlements_provider_connections_provider_connect",
                        column: x => x.provider_connection_id,
                        principalTable: "provider_connections",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "fk_provider_entitlements_tenants_tenant_id",
                        column: x => x.tenant_id,
                        principalTable: "tenants",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "ix_provider_connections_desired_state_status",
                table: "provider_connections",
                columns: new[] { "desired_state", "status" });

            migrationBuilder.CreateIndex(
                name: "ix_provider_connections_provider_id",
                table: "provider_connections",
                column: "provider_id");

            migrationBuilder.CreateIndex(
                name: "ix_provider_connections_tenant_id_created_at",
                table: "provider_connections",
                columns: new[] { "tenant_id", "created_at" });

            migrationBuilder.CreateIndex(
                name: "ix_provider_connections_tenant_id_display_name",
                table: "provider_connections",
                columns: new[] { "tenant_id", "display_name" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_provider_entitlements_provider_connection_id_exchange_code_",
                table: "provider_entitlements",
                columns: new[] { "provider_connection_id", "exchange_code", "segment_code", "data_type" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_provider_entitlements_tenant_id",
                table: "provider_entitlements",
                column: "tenant_id");

            migrationBuilder.CreateIndex(
                name: "ix_providers_code",
                table: "providers",
                column: "code",
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "provider_entitlements");

            migrationBuilder.DropTable(
                name: "provider_connections");

            migrationBuilder.DropTable(
                name: "providers");
        }
    }
}
