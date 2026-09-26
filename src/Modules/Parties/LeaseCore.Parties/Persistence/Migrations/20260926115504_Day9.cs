using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace LeaseCore.Parties.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class Day9 : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<long[]>(
                name: "partner_ids",
                schema: "parties",
                table: "parties_history",
                type: "bigint[]",
                nullable: true);

            migrationBuilder.AddColumn<long[]>(
                name: "partner_ids",
                schema: "parties",
                table: "parties",
                type: "bigint[]",
                nullable: false,
                defaultValue: new long[0]);

            migrationBuilder.CreateIndex(
                name: "ix_parties_partner_ids",
                schema: "parties",
                table: "parties",
                column: "partner_ids")
                .Annotation("Npgsql:IndexMethod", "gin");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "ix_parties_partner_ids",
                schema: "parties",
                table: "parties");

            migrationBuilder.DropColumn(
                name: "partner_ids",
                schema: "parties",
                table: "parties_history");

            migrationBuilder.DropColumn(
                name: "partner_ids",
                schema: "parties",
                table: "parties");
        }
    }
}
