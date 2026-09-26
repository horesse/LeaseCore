using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace LeaseCore.Infrastructure.Auditing.Migrations
{
    /// <inheritdoc />
    public partial class AuditJournal : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.EnsureSchema(
                name: "audit");

            migrationBuilder.AlterDatabase()
                .Annotation("Npgsql:PostgresExtension:ltree", ",,");

            migrationBuilder.CreateTable(
                name: "entries",
                schema: "audit",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    occurred_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    user_id = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    user_name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    correlation_id = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    entity = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    entity_id = table.Column<long>(type: "bigint", nullable: true),
                    action = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    root_entity = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    root_id = table.Column<long>(type: "bigint", nullable: true),
                    owner_unit_path = table.Column<string>(type: "ltree", nullable: true),
                    changes = table.Column<string>(type: "jsonb", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_entries", x => x.id);
                });

            migrationBuilder.CreateIndex(
                name: "ix_entries_correlation_id",
                schema: "audit",
                table: "entries",
                column: "correlation_id");

            migrationBuilder.CreateIndex(
                name: "ix_entries_entity_entity_id",
                schema: "audit",
                table: "entries",
                columns: new[] { "entity", "entity_id" });

            migrationBuilder.CreateIndex(
                name: "ix_entries_occurred_at",
                schema: "audit",
                table: "entries",
                column: "occurred_at");

            migrationBuilder.CreateIndex(
                name: "ix_entries_owner_unit_path",
                schema: "audit",
                table: "entries",
                column: "owner_unit_path")
                .Annotation("Npgsql:IndexMethod", "gist");

            migrationBuilder.CreateIndex(
                name: "ix_entries_root_entity_root_id",
                schema: "audit",
                table: "entries",
                columns: new[] { "root_entity", "root_id" });

            // CMN-3: the journal is append-only.
            migrationBuilder.Sql("""
                create function audit.entries_are_append_only() returns trigger language plpgsql as $$
                begin
                    raise exception 'Audit entry % cannot be changed or deleted', old.id using errcode = 'restrict_violation';
                end
                $$;
                create trigger entries_are_append_only before update or delete on audit.entries
                    for each row execute function audit.entries_are_append_only();
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("drop trigger entries_are_append_only on audit.entries; drop function audit.entries_are_append_only();");

            migrationBuilder.DropTable(
                name: "entries",
                schema: "audit");
        }
    }
}
