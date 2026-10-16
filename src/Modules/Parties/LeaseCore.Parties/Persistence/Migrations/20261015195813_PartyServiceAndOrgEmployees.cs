using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace LeaseCore.Parties.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class PartyServiceAndOrgEmployees : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "change_reason",
                schema: "parties",
                table: "parties_history",
                type: "character varying(500)",
                maxLength: 500,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "client",
                schema: "parties",
                table: "parties_history",
                type: "jsonb",
                nullable: true);

            migrationBuilder.AddColumn<DateOnly>(
                name: "effective_from",
                schema: "parties",
                table: "parties_history",
                type: "date",
                nullable: true);

            migrationBuilder.AddColumn<long>(
                name: "manager_id",
                schema: "parties",
                table: "parties_history",
                type: "bigint",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "organization_activity",
                schema: "parties",
                table: "parties_history",
                type: "character varying(400)",
                maxLength: 400,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "organization_head_basis",
                schema: "parties",
                table: "parties_history",
                type: "character varying(20)",
                maxLength: 20,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "organization_head_position",
                schema: "parties",
                table: "parties_history",
                type: "character varying(200)",
                maxLength: 200,
                nullable: true);

            migrationBuilder.AddColumn<DateOnly>(
                name: "organization_registered_on",
                schema: "parties",
                table: "parties_history",
                type: "date",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "organization_registrar",
                schema: "parties",
                table: "parties_history",
                type: "character varying(400)",
                maxLength: 400,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "organization_short_name",
                schema: "parties",
                table: "parties_history",
                type: "character varying(200)",
                maxLength: 200,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "partner",
                schema: "parties",
                table: "parties_history",
                type: "jsonb",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "change_reason",
                schema: "parties",
                table: "parties",
                type: "character varying(500)",
                maxLength: 500,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "client",
                schema: "parties",
                table: "parties",
                type: "jsonb",
                nullable: true);

            migrationBuilder.AddColumn<DateOnly>(
                name: "effective_from",
                schema: "parties",
                table: "parties",
                type: "date",
                nullable: true);

            migrationBuilder.AddColumn<long>(
                name: "manager_id",
                schema: "parties",
                table: "parties",
                type: "bigint",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "organization_activity",
                schema: "parties",
                table: "parties",
                type: "character varying(400)",
                maxLength: 400,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "organization_head_basis",
                schema: "parties",
                table: "parties",
                type: "character varying(20)",
                maxLength: 20,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "organization_head_position",
                schema: "parties",
                table: "parties",
                type: "character varying(200)",
                maxLength: 200,
                nullable: true);

            migrationBuilder.AddColumn<DateOnly>(
                name: "organization_registered_on",
                schema: "parties",
                table: "parties",
                type: "date",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "organization_registrar",
                schema: "parties",
                table: "parties",
                type: "character varying(400)",
                maxLength: 400,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "organization_short_name",
                schema: "parties",
                table: "parties",
                type: "character varying(200)",
                maxLength: 200,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "partner",
                schema: "parties",
                table: "parties",
                type: "jsonb",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "org_employees",
                schema: "parties",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    organization_id = table.Column<long>(type: "bigint", nullable: false),
                    person_id = table.Column<long>(type: "bigint", nullable: false),
                    position = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    department = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    since = table.Column<DateOnly>(type: "date", nullable: true),
                    work_phone = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    work_email = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    mailings = table.Column<string[]>(type: "text[]", nullable: false),
                    authority = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    power_of_attorney = table.Column<string>(type: "jsonb", nullable: true),
                    left_on = table.Column<DateOnly>(type: "date", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_org_employees", x => x.id);
                    table.ForeignKey(
                        name: "fk_org_employees_parties_organization_id",
                        column: x => x.organization_id,
                        principalSchema: "parties",
                        principalTable: "parties",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_org_employees_parties_person_id",
                        column: x => x.person_id,
                        principalSchema: "parties",
                        principalTable: "parties",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "party_files",
                schema: "parties",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    party_id = table.Column<long>(type: "bigint", nullable: false),
                    name = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: false),
                    kind = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: false),
                    size = table.Column<long>(type: "bigint", nullable: false),
                    storage_key = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    uploaded_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    uploaded_by = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    uploaded_by_name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_party_files", x => x.id);
                    table.ForeignKey(
                        name: "fk_party_files_parties_party_id",
                        column: x => x.party_id,
                        principalSchema: "parties",
                        principalTable: "parties",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "ix_parties_manager_id",
                schema: "parties",
                table: "parties",
                column: "manager_id");

            migrationBuilder.CreateIndex(
                name: "ix_org_employees_organization_id_person_id",
                schema: "parties",
                table: "org_employees",
                columns: new[] { "organization_id", "person_id" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_org_employees_person_id",
                schema: "parties",
                table: "org_employees",
                column: "person_id");

            migrationBuilder.CreateIndex(
                name: "ix_party_files_party_id",
                schema: "parties",
                table: "party_files",
                column: "party_id");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "org_employees",
                schema: "parties");

            migrationBuilder.DropTable(
                name: "party_files",
                schema: "parties");

            migrationBuilder.DropIndex(
                name: "ix_parties_manager_id",
                schema: "parties",
                table: "parties");

            migrationBuilder.DropColumn(
                name: "change_reason",
                schema: "parties",
                table: "parties_history");

            migrationBuilder.DropColumn(
                name: "client",
                schema: "parties",
                table: "parties_history");

            migrationBuilder.DropColumn(
                name: "effective_from",
                schema: "parties",
                table: "parties_history");

            migrationBuilder.DropColumn(
                name: "manager_id",
                schema: "parties",
                table: "parties_history");

            migrationBuilder.DropColumn(
                name: "organization_activity",
                schema: "parties",
                table: "parties_history");

            migrationBuilder.DropColumn(
                name: "organization_head_basis",
                schema: "parties",
                table: "parties_history");

            migrationBuilder.DropColumn(
                name: "organization_head_position",
                schema: "parties",
                table: "parties_history");

            migrationBuilder.DropColumn(
                name: "organization_registered_on",
                schema: "parties",
                table: "parties_history");

            migrationBuilder.DropColumn(
                name: "organization_registrar",
                schema: "parties",
                table: "parties_history");

            migrationBuilder.DropColumn(
                name: "organization_short_name",
                schema: "parties",
                table: "parties_history");

            migrationBuilder.DropColumn(
                name: "partner",
                schema: "parties",
                table: "parties_history");

            migrationBuilder.DropColumn(
                name: "change_reason",
                schema: "parties",
                table: "parties");

            migrationBuilder.DropColumn(
                name: "client",
                schema: "parties",
                table: "parties");

            migrationBuilder.DropColumn(
                name: "effective_from",
                schema: "parties",
                table: "parties");

            migrationBuilder.DropColumn(
                name: "manager_id",
                schema: "parties",
                table: "parties");

            migrationBuilder.DropColumn(
                name: "organization_activity",
                schema: "parties",
                table: "parties");

            migrationBuilder.DropColumn(
                name: "organization_head_basis",
                schema: "parties",
                table: "parties");

            migrationBuilder.DropColumn(
                name: "organization_head_position",
                schema: "parties",
                table: "parties");

            migrationBuilder.DropColumn(
                name: "organization_registered_on",
                schema: "parties",
                table: "parties");

            migrationBuilder.DropColumn(
                name: "organization_registrar",
                schema: "parties",
                table: "parties");

            migrationBuilder.DropColumn(
                name: "organization_short_name",
                schema: "parties",
                table: "parties");

            migrationBuilder.DropColumn(
                name: "partner",
                schema: "parties",
                table: "parties");
        }
    }
}
