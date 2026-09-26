using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace LeaseCore.Origination.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class Day9 : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<long>(
                name: "created_by_partner_id",
                schema: "origination",
                table: "applications",
                type: "bigint",
                nullable: true);

            migrationBuilder.AddColumn<long[]>(
                name: "partner_ids",
                schema: "origination",
                table: "applications",
                type: "bigint[]",
                nullable: false,
                defaultValue: new long[0]);

            migrationBuilder.AddColumn<bool>(
                name: "internal",
                schema: "origination",
                table: "application_files",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.CreateIndex(
                name: "ix_applications_partner_ids",
                schema: "origination",
                table: "applications",
                column: "partner_ids")
                .Annotation("Npgsql:IndexMethod", "gin");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "ix_applications_partner_ids",
                schema: "origination",
                table: "applications");

            migrationBuilder.DropColumn(
                name: "created_by_partner_id",
                schema: "origination",
                table: "applications");

            migrationBuilder.DropColumn(
                name: "partner_ids",
                schema: "origination",
                table: "applications");

            migrationBuilder.DropColumn(
                name: "internal",
                schema: "origination",
                table: "application_files");
        }
    }
}
