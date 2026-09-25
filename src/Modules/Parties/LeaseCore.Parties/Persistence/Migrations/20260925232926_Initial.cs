using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace LeaseCore.Parties.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class Initial : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.EnsureSchema(
                name: "parties");

            migrationBuilder.AlterDatabase()
                .Annotation("Npgsql:PostgresExtension:ltree", ",,");

            migrationBuilder.CreateTable(
                name: "org_units",
                schema: "parties",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    parent_id = table.Column<long>(type: "bigint", nullable: true),
                    code = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    path = table.Column<string>(type: "ltree", nullable: false),
                    valid_from = table.Column<DateOnly>(type: "date", nullable: false),
                    valid_to = table.Column<DateOnly>(type: "date", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_org_units", x => x.id);
                    table.ForeignKey(
                        name: "fk_org_units_org_units_parent_id",
                        column: x => x.parent_id,
                        principalSchema: "parties",
                        principalTable: "org_units",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "parties",
                schema: "parties",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:IdentitySequenceOptions", "'100000', '1', '', '', 'False', '1'")
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    kind = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    display_name = table.Column<string>(type: "character varying(400)", maxLength: 400, nullable: false),
                    unp = table.Column<string>(type: "character varying(9)", maxLength: 9, nullable: true),
                    roles = table.Column<string>(type: "jsonb", nullable: false),
                    contacts = table.Column<string>(type: "jsonb", nullable: false),
                    addresses = table.Column<string>(type: "jsonb", nullable: false),
                    bank_accounts = table.Column<string>(type: "jsonb", nullable: false),
                    owner_unit_id = table.Column<long>(type: "bigint", nullable: false),
                    owner_unit_path = table.Column<string>(type: "ltree", nullable: false),
                    organization_head_name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    organization_legal_form = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: true),
                    organization_name = table.Column<string>(type: "character varying(400)", maxLength: 400, nullable: true),
                    person_birth_date = table.Column<DateOnly>(type: "date", nullable: true),
                    person_document_number = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: true),
                    person_document_type = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: true),
                    person_first_name = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    person_last_name = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    person_middle_name = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_parties", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "parties_history",
                schema: "parties",
                columns: table => new
                {
                    history_id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityAlwaysColumn),
                    addresses = table.Column<string>(type: "jsonb", nullable: true),
                    bank_accounts = table.Column<string>(type: "jsonb", nullable: true),
                    changed_by = table.Column<string>(type: "text", nullable: true),
                    changed_by_name = table.Column<string>(type: "text", nullable: true),
                    contacts = table.Column<string>(type: "jsonb", nullable: true),
                    correlation_id = table.Column<string>(type: "text", nullable: true),
                    display_name = table.Column<string>(type: "character varying(400)", maxLength: 400, nullable: true),
                    extra = table.Column<string>(type: "jsonb", nullable: true),
                    id = table.Column<long>(type: "bigint", nullable: true),
                    kind = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: true),
                    operation = table.Column<short>(type: "smallint", nullable: false),
                    organization_head_name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    organization_legal_form = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: true),
                    organization_name = table.Column<string>(type: "character varying(400)", maxLength: 400, nullable: true),
                    owner_unit_id = table.Column<long>(type: "bigint", nullable: true),
                    owner_unit_path = table.Column<string>(type: "ltree", nullable: true),
                    person_birth_date = table.Column<DateOnly>(type: "date", nullable: true),
                    person_document_number = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: true),
                    person_document_type = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: true),
                    person_first_name = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    person_last_name = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    person_middle_name = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    reason = table.Column<string>(type: "text", nullable: true),
                    roles = table.Column<string>(type: "jsonb", nullable: true),
                    sys_from = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    sys_to = table.Column<DateTime>(type: "timestamp with time zone", nullable: false, defaultValueSql: "'infinity'::timestamp with time zone"),
                    unp = table.Column<string>(type: "character varying(9)", maxLength: 9, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_parties_history", x => x.history_id);
                });

            migrationBuilder.CreateTable(
                name: "employees",
                schema: "parties",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    party_id = table.Column<long>(type: "bigint", nullable: false),
                    personnel_number = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    hired_on = table.Column<DateOnly>(type: "date", nullable: false),
                    dismissed_on = table.Column<DateOnly>(type: "date", nullable: true),
                    account_subject = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    position = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    unit_id = table.Column<long>(type: "bigint", nullable: false),
                    owner_unit_path = table.Column<string>(type: "ltree", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_employees", x => x.id);
                    table.ForeignKey(
                        name: "fk_employees_org_units_unit_id",
                        column: x => x.unit_id,
                        principalSchema: "parties",
                        principalTable: "org_units",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_employees_parties_party_id",
                        column: x => x.party_id,
                        principalSchema: "parties",
                        principalTable: "parties",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "employee_assignments",
                schema: "parties",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    unit_id = table.Column<long>(type: "bigint", nullable: false),
                    unit_path = table.Column<string>(type: "ltree", nullable: false),
                    from = table.Column<DateOnly>(type: "date", nullable: false),
                    to = table.Column<DateOnly>(type: "date", nullable: true),
                    employee_id = table.Column<long>(type: "bigint", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_employee_assignments", x => x.id);
                    table.ForeignKey(
                        name: "fk_employee_assignments_employees_employee_id",
                        column: x => x.employee_id,
                        principalSchema: "parties",
                        principalTable: "employees",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "ix_employee_assignments_employee_id",
                schema: "parties",
                table: "employee_assignments",
                column: "employee_id");

            migrationBuilder.CreateIndex(
                name: "ix_employees_account_subject",
                schema: "parties",
                table: "employees",
                column: "account_subject",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_employees_owner_unit_path",
                schema: "parties",
                table: "employees",
                column: "owner_unit_path")
                .Annotation("Npgsql:IndexMethod", "gist");

            migrationBuilder.CreateIndex(
                name: "ix_employees_party_id",
                schema: "parties",
                table: "employees",
                column: "party_id",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_employees_personnel_number",
                schema: "parties",
                table: "employees",
                column: "personnel_number",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_employees_unit_id",
                schema: "parties",
                table: "employees",
                column: "unit_id");

            migrationBuilder.CreateIndex(
                name: "ix_org_units_code",
                schema: "parties",
                table: "org_units",
                column: "code",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_org_units_parent_id",
                schema: "parties",
                table: "org_units",
                column: "parent_id");

            migrationBuilder.CreateIndex(
                name: "ix_org_units_path",
                schema: "parties",
                table: "org_units",
                column: "path")
                .Annotation("Npgsql:IndexMethod", "gist");

            migrationBuilder.CreateIndex(
                name: "ix_parties_display_name",
                schema: "parties",
                table: "parties",
                column: "display_name");

            migrationBuilder.CreateIndex(
                name: "ix_parties_owner_unit_path",
                schema: "parties",
                table: "parties",
                column: "owner_unit_path")
                .Annotation("Npgsql:IndexMethod", "gist");

            migrationBuilder.CreateIndex(
                name: "ix_parties_unp",
                schema: "parties",
                table: "parties",
                column: "unp",
                unique: true,
                filter: "unp IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "ix_parties_history_id_sys_from",
                schema: "parties",
                table: "parties_history",
                columns: new[] { "id", "sys_from" },
                descending: new[] { false, true });

            // PER-5: one person per identity document. EF Core 10 has no HasIndex for complex-property
            // columns, so the index is created here by hand.
            migrationBuilder.Sql(
                "CREATE UNIQUE INDEX ix_parties_person_document ON parties.parties (person_document_type, person_document_number) " +
                "WHERE person_document_number IS NOT NULL;");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "employee_assignments",
                schema: "parties");

            migrationBuilder.DropTable(
                name: "parties_history",
                schema: "parties");

            migrationBuilder.DropTable(
                name: "employees",
                schema: "parties");

            migrationBuilder.DropTable(
                name: "org_units",
                schema: "parties");

            migrationBuilder.DropTable(
                name: "parties",
                schema: "parties");
        }
    }
}
