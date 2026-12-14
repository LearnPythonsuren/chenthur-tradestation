using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace TradeStation.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class MarketDataEngine : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AlterDatabase()
                .Annotation("Npgsql:PostgresExtension:pg_trgm", ",,");

            migrationBuilder.CreateTable(
                name: "exchanges",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    code = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    name = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    country_code = table.Column<string>(type: "character varying(2)", maxLength: 2, nullable: true),
                    timezone = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    calendar_code = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: true),
                    is_synthetic = table.Column<bool>(type: "boolean", nullable: false),
                    active = table.Column<bool>(type: "boolean", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_exchanges", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "instrument_master_syncs",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    provider_id = table.Column<Guid>(type: "uuid", nullable: false),
                    provider_code = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false),
                    provider_exchange = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    status = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    lease_owner = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    lease_expires_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    started_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    completed_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    last_succeeded_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    master_version = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    instrument_count = table.Column<int>(type: "integer", nullable: false),
                    added_count = table.Column<int>(type: "integer", nullable: false),
                    retired_count = table.Column<int>(type: "integer", nullable: false),
                    skipped_count = table.Column<int>(type: "integer", nullable: false),
                    error_code = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    error_message = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_instrument_master_syncs", x => x.id);
                    table.ForeignKey(
                        name: "fk_instrument_master_syncs_providers_provider_id",
                        column: x => x.provider_id,
                        principalTable: "providers",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "instruments",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    exchange_id = table.Column<Guid>(type: "uuid", nullable: false),
                    exchange_code = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    segment_code = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    canonical_symbol = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    display_name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    asset_class = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    instrument_type = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    base_currency = table.Column<string>(type: "character varying(3)", maxLength: 3, nullable: true),
                    quote_currency = table.Column<string>(type: "character varying(3)", maxLength: 3, nullable: false),
                    expiry_date = table.Column<DateOnly>(type: "date", nullable: true),
                    strike_price = table.Column<decimal>(type: "numeric(28,8)", precision: 28, scale: 8, nullable: true),
                    option_type = table.Column<string>(type: "character varying(8)", maxLength: 8, nullable: true),
                    lot_size = table.Column<decimal>(type: "numeric(28,8)", precision: 28, scale: 8, nullable: true),
                    tick_size = table.Column<decimal>(type: "numeric(28,8)", precision: 28, scale: 8, nullable: true),
                    isin = table.Column<string>(type: "character varying(12)", maxLength: 12, nullable: true),
                    underlying = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    active = table.Column<bool>(type: "boolean", nullable: false),
                    search_text = table.Column<string>(type: "character varying(600)", maxLength: 600, nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_instruments", x => x.id);
                    table.ForeignKey(
                        name: "fk_instruments_exchanges_exchange_id",
                        column: x => x.exchange_id,
                        principalTable: "exchanges",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "provider_instrument_mappings",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    provider_id = table.Column<Guid>(type: "uuid", nullable: false),
                    provider_code = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false),
                    exchange_id = table.Column<Guid>(type: "uuid", nullable: false),
                    instrument_id = table.Column<Guid>(type: "uuid", nullable: false),
                    provider_exchange = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    provider_symbol = table.Column<string>(type: "character varying(150)", maxLength: 150, nullable: false),
                    provider_token = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    provider_short_symbol = table.Column<string>(type: "character varying(150)", maxLength: 150, nullable: true),
                    master_version = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    valid_from = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    valid_to = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_provider_instrument_mappings", x => x.id);
                    table.ForeignKey(
                        name: "fk_provider_instrument_mappings_exchanges_exchange_id",
                        column: x => x.exchange_id,
                        principalTable: "exchanges",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_provider_instrument_mappings_instruments_instrument_id",
                        column: x => x.instrument_id,
                        principalTable: "instruments",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "fk_provider_instrument_mappings_providers_provider_id",
                        column: x => x.provider_id,
                        principalTable: "providers",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "ix_exchanges_code",
                table: "exchanges",
                column: "code",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_instrument_master_syncs_provider_id_provider_exchange",
                table: "instrument_master_syncs",
                columns: new[] { "provider_id", "provider_exchange" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_instruments_canonical_symbol",
                table: "instruments",
                column: "canonical_symbol");

            migrationBuilder.CreateIndex(
                name: "ix_instruments_exchange_code_segment_code_active",
                table: "instruments",
                columns: new[] { "exchange_code", "segment_code", "active" });

            migrationBuilder.CreateIndex(
                name: "ix_instruments_exchange_id_segment_code_canonical_symbol",
                table: "instruments",
                columns: new[] { "exchange_id", "segment_code", "canonical_symbol" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_instruments_search_text_trgm",
                table: "instruments",
                column: "search_text")
                .Annotation("Npgsql:IndexMethod", "gin")
                .Annotation("Npgsql:IndexOperators", new[] { "gin_trgm_ops" });

            migrationBuilder.CreateIndex(
                name: "ix_provider_instrument_mappings_exchange_id",
                table: "provider_instrument_mappings",
                column: "exchange_id");

            migrationBuilder.CreateIndex(
                name: "ix_provider_instrument_mappings_instrument_id_provider_id",
                table: "provider_instrument_mappings",
                columns: new[] { "instrument_id", "provider_id" });

            migrationBuilder.CreateIndex(
                name: "ix_provider_instrument_mappings_token",
                table: "provider_instrument_mappings",
                columns: new[] { "provider_id", "provider_exchange", "provider_token" });

            migrationBuilder.CreateIndex(
                name: "ux_provider_instrument_mappings_current_symbol",
                table: "provider_instrument_mappings",
                columns: new[] { "provider_id", "provider_exchange", "provider_symbol" },
                unique: true,
                filter: "valid_to IS NULL");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "instrument_master_syncs");

            migrationBuilder.DropTable(
                name: "provider_instrument_mappings");

            migrationBuilder.DropTable(
                name: "instruments");

            migrationBuilder.DropTable(
                name: "exchanges");

            migrationBuilder.AlterDatabase()
                .OldAnnotation("Npgsql:PostgresExtension:pg_trgm", ",,");
        }
    }
}
