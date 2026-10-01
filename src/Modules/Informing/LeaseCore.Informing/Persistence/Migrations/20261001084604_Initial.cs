using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace LeaseCore.Informing.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class Initial : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.EnsureSchema(
                name: "informing");

            migrationBuilder.AlterDatabase()
                .Annotation("Npgsql:PostgresExtension:ltree", ",,");

            migrationBuilder.CreateTable(
                name: "files",
                schema: "informing",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    name = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: false),
                    size = table.Column<long>(type: "bigint", nullable: false),
                    content_type = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    storage_key = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    uploaded_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    uploaded_by_name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_files", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "letters",
                schema: "informing",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    subscription_id = table.Column<long>(type: "bigint", nullable: false),
                    subscription_name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    @event = table.Column<string>(name: "event", type: "character varying(40)", maxLength: 40, nullable: false),
                    occurrence_key = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    repeat = table.Column<int>(type: "integer", nullable: false),
                    contract_id = table.Column<long>(type: "bigint", nullable: false),
                    contract_number = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: false),
                    client_id = table.Column<long>(type: "bigint", nullable: false),
                    client_name = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: false),
                    product_id = table.Column<long>(type: "bigint", nullable: false),
                    owner_unit_path = table.Column<string>(type: "ltree", nullable: false),
                    event_date = table.Column<DateOnly>(type: "date", nullable: false),
                    data = table.Column<string>(type: "jsonb", nullable: false),
                    mode = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    send_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    status = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    reason = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: true),
                    attempts = table.Column<int>(type: "integer", nullable: false),
                    next_attempt_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    composed_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    sent_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    recipient = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    subject = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    body = table.Column<string>(type: "text", nullable: true),
                    files = table.Column<string>(type: "jsonb", nullable: false),
                    history = table.Column<string>(type: "jsonb", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_letters", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "settings",
                schema: "informing",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false),
                    batch_times = table.Column<string[]>(type: "text[]", nullable: false),
                    time_zone = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    skip_days_off = table.Column<bool>(type: "boolean", nullable: false),
                    sender_name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    sender_address = table.Column<string>(type: "character varying(320)", maxLength: 320, nullable: false),
                    reply_to = table.Column<string>(type: "character varying(320)", maxLength: 320, nullable: true),
                    max_attempts = table.Column<int>(type: "integer", nullable: false),
                    retry_minutes = table.Column<int>(type: "integer", nullable: false),
                    max_attachments_mb = table.Column<int>(type: "integer", nullable: false),
                    retention_months = table.Column<int>(type: "integer", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    updated_by_name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_settings", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "templates",
                schema: "informing",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    subject = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: false),
                    body = table.Column<string>(type: "character varying(20000)", maxLength: 20000, nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    updated_by_name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_templates", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "subscriptions",
                schema: "informing",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    @event = table.Column<string>(name: "event", type: "character varying(40)", maxLength: 40, nullable: false),
                    enabled = table.Column<bool>(type: "boolean", nullable: false),
                    offset_days = table.Column<int>(type: "integer", nullable: false),
                    working_days_only = table.Column<bool>(type: "boolean", nullable: false),
                    mode = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    product_ids = table.Column<long[]>(type: "bigint[]", nullable: false),
                    excluded_product_ids = table.Column<long[]>(type: "bigint[]", nullable: false),
                    conditions = table.Column<string>(type: "jsonb", nullable: false),
                    formula = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: true),
                    template_id = table.Column<long>(type: "bigint", nullable: false),
                    attachments = table.Column<string>(type: "jsonb", nullable: false),
                    repeat_every_days = table.Column<int>(type: "integer", nullable: true),
                    repeat_times = table.Column<int>(type: "integer", nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    updated_by_name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    version = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_subscriptions", x => x.id);
                    table.ForeignKey(
                        name: "fk_subscriptions_templates_template_id",
                        column: x => x.template_id,
                        principalSchema: "informing",
                        principalTable: "templates",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "ix_letters_contract_id",
                schema: "informing",
                table: "letters",
                column: "contract_id");

            migrationBuilder.CreateIndex(
                name: "ix_letters_created_at",
                schema: "informing",
                table: "letters",
                column: "created_at");

            migrationBuilder.CreateIndex(
                name: "ix_letters_owner_unit_path",
                schema: "informing",
                table: "letters",
                column: "owner_unit_path")
                .Annotation("Npgsql:IndexMethod", "gist");

            migrationBuilder.CreateIndex(
                name: "ix_letters_status_send_at",
                schema: "informing",
                table: "letters",
                columns: new[] { "status", "send_at" });

            migrationBuilder.CreateIndex(
                name: "ix_letters_subscription_id_occurrence_key_repeat",
                schema: "informing",
                table: "letters",
                columns: new[] { "subscription_id", "occurrence_key", "repeat" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_subscriptions_event",
                schema: "informing",
                table: "subscriptions",
                column: "event");

            migrationBuilder.CreateIndex(
                name: "ix_subscriptions_template_id",
                schema: "informing",
                table: "subscriptions",
                column: "template_id");

            migrationBuilder.CreateIndex(
                name: "ix_templates_name",
                schema: "informing",
                table: "templates",
                column: "name",
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "files",
                schema: "informing");

            migrationBuilder.DropTable(
                name: "letters",
                schema: "informing");

            migrationBuilder.DropTable(
                name: "settings",
                schema: "informing");

            migrationBuilder.DropTable(
                name: "subscriptions",
                schema: "informing");

            migrationBuilder.DropTable(
                name: "templates",
                schema: "informing");
        }
    }
}
