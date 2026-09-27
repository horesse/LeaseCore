using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace LeaseCore.Reference.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class LookupCoefficients : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<decimal>(
                name: "value",
                schema: "reference",
                table: "dictionary_entries_history",
                type: "numeric(18,6)",
                precision: 18,
                scale: 6,
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "value",
                schema: "reference",
                table: "dictionary_entries",
                type: "numeric(18,6)",
                precision: 18,
                scale: 6,
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "value",
                schema: "reference",
                table: "dictionary_entries_history");

            migrationBuilder.DropColumn(
                name: "value",
                schema: "reference",
                table: "dictionary_entries");
        }
    }
}
