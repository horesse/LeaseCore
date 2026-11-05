using System;
using System.Collections.Generic;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace LeaseCore.Parties.Persistence.Migrations;

/// <inheritdoc />
public partial class AccessRolesAndAssignments : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<long>(
            name: "assignment_id",
            schema: "parties",
            table: "unit_access_requests",
            type: "bigint",
            nullable: true);

        migrationBuilder.AddColumn<long>(
            name: "role_id",
            schema: "parties",
            table: "unit_access_requests",
            type: "bigint",
            nullable: true);

        migrationBuilder.CreateTable(
            name: "access_roles",
            schema: "parties",
            columns: table => new
            {
                id = table.Column<long>(type: "bigint", nullable: false)
                    .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                code = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: true),
                name = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                description = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: false),
                permissions = table.Column<List<string>>(type: "text[]", nullable: false),
                created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                changed_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                changed_by = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                changed_by_name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                deleted_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_access_roles", x => x.id);
            });

        migrationBuilder.CreateTable(
            name: "partner_accounts",
            schema: "parties",
            columns: table => new
            {
                subject = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                party_id = table.Column<long>(type: "bigint", nullable: false),
                org_employee_id = table.Column<long>(type: "bigint", nullable: true),
                linked_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                linked_by = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                linked_by_name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_partner_accounts", x => x.subject);
                table.ForeignKey(
                    name: "fk_partner_accounts_org_employees_org_employee_id",
                    column: x => x.org_employee_id,
                    principalSchema: "parties",
                    principalTable: "org_employees",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "fk_partner_accounts_parties_party_id",
                    column: x => x.party_id,
                    principalSchema: "parties",
                    principalTable: "parties",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "unit_access_settings",
            schema: "parties",
            columns: table => new
            {
                unit_id = table.Column<long>(type: "bigint", nullable: false),
                accepts_requests = table.Column<bool>(type: "boolean", nullable: false),
                max_days = table.Column<int>(type: "integer", nullable: false),
                changed_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                changed_by = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_unit_access_settings", x => x.unit_id);
                table.ForeignKey(
                    name: "fk_unit_access_settings_org_units_unit_id",
                    column: x => x.unit_id,
                    principalSchema: "parties",
                    principalTable: "org_units",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateTable(
            name: "access_assignments",
            schema: "parties",
            columns: table => new
            {
                id = table.Column<long>(type: "bigint", nullable: false)
                    .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                employee_id = table.Column<long>(type: "bigint", nullable: false),
                role_id = table.Column<long>(type: "bigint", nullable: false),
                unit_id = table.Column<long>(type: "bigint", nullable: true),
                include_children = table.Column<bool>(type: "boolean", nullable: false),
                starts_on = table.Column<DateOnly>(type: "date", nullable: false),
                ends_on = table.Column<DateOnly>(type: "date", nullable: true),
                basis = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: false),
                request_id = table.Column<long>(type: "bigint", nullable: true),
                assigned_by = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                assigned_by_name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                assigned_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                closed_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                closed_by = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                closed_by_name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_access_assignments", x => x.id);
                table.ForeignKey(
                    name: "fk_access_assignments_access_roles_role_id",
                    column: x => x.role_id,
                    principalSchema: "parties",
                    principalTable: "access_roles",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "fk_access_assignments_employees_employee_id",
                    column: x => x.employee_id,
                    principalSchema: "parties",
                    principalTable: "employees",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "fk_access_assignments_org_units_unit_id",
                    column: x => x.unit_id,
                    principalSchema: "parties",
                    principalTable: "org_units",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "fk_access_assignments_unit_access_requests_request_id",
                    column: x => x.request_id,
                    principalSchema: "parties",
                    principalTable: "unit_access_requests",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateIndex(
            name: "ix_unit_access_requests_role_id",
            schema: "parties",
            table: "unit_access_requests",
            column: "role_id");

        migrationBuilder.CreateIndex(
            name: "ix_access_assignments_employee_id",
            schema: "parties",
            table: "access_assignments",
            column: "employee_id");

        migrationBuilder.CreateIndex(
            name: "ix_access_assignments_ends_on",
            schema: "parties",
            table: "access_assignments",
            column: "ends_on",
            filter: "closed_at IS NULL");

        migrationBuilder.CreateIndex(
            name: "ix_access_assignments_request_id",
            schema: "parties",
            table: "access_assignments",
            column: "request_id");

        migrationBuilder.CreateIndex(
            name: "ix_access_assignments_role_id",
            schema: "parties",
            table: "access_assignments",
            column: "role_id");

        migrationBuilder.CreateIndex(
            name: "ix_access_assignments_unit_id",
            schema: "parties",
            table: "access_assignments",
            column: "unit_id");

        migrationBuilder.CreateIndex(
            name: "ix_access_roles_code",
            schema: "parties",
            table: "access_roles",
            column: "code",
            unique: true,
            filter: "code IS NOT NULL");

        migrationBuilder.CreateIndex(
            name: "ix_access_roles_name",
            schema: "parties",
            table: "access_roles",
            column: "name",
            unique: true,
            filter: "deleted_at IS NULL");

        migrationBuilder.CreateIndex(
            name: "ix_partner_accounts_org_employee_id",
            schema: "parties",
            table: "partner_accounts",
            column: "org_employee_id");

        migrationBuilder.CreateIndex(
            name: "ix_partner_accounts_party_id",
            schema: "parties",
            table: "partner_accounts",
            column: "party_id");

        migrationBuilder.AddForeignKey(
            name: "fk_unit_access_requests_access_roles_role_id",
            schema: "parties",
            table: "unit_access_requests",
            column: "role_id",
            principalSchema: "parties",
            principalTable: "access_roles",
            principalColumn: "id",
            onDelete: ReferentialAction.Restrict);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropForeignKey(
            name: "fk_unit_access_requests_access_roles_role_id",
            schema: "parties",
            table: "unit_access_requests");

        migrationBuilder.DropTable(
            name: "access_assignments",
            schema: "parties");

        migrationBuilder.DropTable(
            name: "partner_accounts",
            schema: "parties");

        migrationBuilder.DropTable(
            name: "unit_access_settings",
            schema: "parties");

        migrationBuilder.DropTable(
            name: "access_roles",
            schema: "parties");

        migrationBuilder.DropIndex(
            name: "ix_unit_access_requests_role_id",
            schema: "parties",
            table: "unit_access_requests");

        migrationBuilder.DropColumn(
            name: "assignment_id",
            schema: "parties",
            table: "unit_access_requests");

        migrationBuilder.DropColumn(
            name: "role_id",
            schema: "parties",
            table: "unit_access_requests");
    }
}
