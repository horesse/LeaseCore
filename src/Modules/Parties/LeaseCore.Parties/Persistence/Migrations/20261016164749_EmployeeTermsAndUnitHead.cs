using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace LeaseCore.Parties.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class EmployeeTermsAndUnitHead : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<long>(
                name: "head_employee_id",
                schema: "parties",
                table: "org_units",
                type: "bigint",
                nullable: true);

            migrationBuilder.AlterColumn<string>(
                name: "account_subject",
                schema: "parties",
                table: "employees",
                type: "character varying(64)",
                maxLength: 64,
                nullable: true,
                oldClrType: typeof(string),
                oldType: "character varying(64)",
                oldMaxLength: 64);

            migrationBuilder.AddColumn<string>(
                name: "contract",
                schema: "parties",
                table: "employees",
                type: "character varying(20)",
                maxLength: 20,
                nullable: false,
                defaultValue: "Labor");

            migrationBuilder.AddColumn<string>(
                name: "extension",
                schema: "parties",
                table: "employees",
                type: "character varying(20)",
                maxLength: 20,
                nullable: true);

            migrationBuilder.AddColumn<DateOnly>(
                name: "probation_until",
                schema: "parties",
                table: "employees",
                type: "date",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "work_email",
                schema: "parties",
                table: "employees",
                type: "character varying(255)",
                maxLength: 255,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "work_phone",
                schema: "parties",
                table: "employees",
                type: "character varying(50)",
                maxLength: 50,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "order",
                schema: "parties",
                table: "employee_assignments",
                type: "character varying(100)",
                maxLength: 100,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "position",
                schema: "parties",
                table: "employee_assignments",
                type: "character varying(200)",
                maxLength: 200,
                nullable: true);

            // The periods recorded so far keep the position the employee has now: the only one known.
            migrationBuilder.Sql("""
                UPDATE parties.employee_assignments a SET position = e.position
                FROM parties.employees e WHERE a.employee_id = e.id AND a.position IS NULL;
                """);

            migrationBuilder.CreateIndex(
                name: "ix_org_units_head_employee_id",
                schema: "parties",
                table: "org_units",
                column: "head_employee_id");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "ix_org_units_head_employee_id",
                schema: "parties",
                table: "org_units");

            migrationBuilder.DropColumn(
                name: "head_employee_id",
                schema: "parties",
                table: "org_units");

            migrationBuilder.DropColumn(
                name: "contract",
                schema: "parties",
                table: "employees");

            migrationBuilder.DropColumn(
                name: "extension",
                schema: "parties",
                table: "employees");

            migrationBuilder.DropColumn(
                name: "probation_until",
                schema: "parties",
                table: "employees");

            migrationBuilder.DropColumn(
                name: "work_email",
                schema: "parties",
                table: "employees");

            migrationBuilder.DropColumn(
                name: "work_phone",
                schema: "parties",
                table: "employees");

            migrationBuilder.DropColumn(
                name: "order",
                schema: "parties",
                table: "employee_assignments");

            migrationBuilder.DropColumn(
                name: "position",
                schema: "parties",
                table: "employee_assignments");

            migrationBuilder.AlterColumn<string>(
                name: "account_subject",
                schema: "parties",
                table: "employees",
                type: "character varying(64)",
                maxLength: 64,
                nullable: false,
                defaultValue: "",
                oldClrType: typeof(string),
                oldType: "character varying(64)",
                oldMaxLength: 64,
                oldNullable: true);
        }
    }
}
