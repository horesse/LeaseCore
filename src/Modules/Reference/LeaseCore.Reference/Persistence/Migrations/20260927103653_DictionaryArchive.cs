using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace LeaseCore.Reference.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class DictionaryArchive : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "description",
                schema: "reference",
                table: "dictionaries",
                type: "character varying(1000)",
                maxLength: 1000,
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "is_archived",
                schema: "reference",
                table: "dictionaries",
                type: "boolean",
                nullable: false,
                defaultValue: false);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "description",
                schema: "reference",
                table: "dictionaries");

            migrationBuilder.DropColumn(
                name: "is_archived",
                schema: "reference",
                table: "dictionaries");
        }
    }
}
