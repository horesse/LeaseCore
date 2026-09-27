using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace LeaseCore.Catalog.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class CharacteristicUnique : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "rules_unique",
                schema: "catalog",
                table: "characteristics",
                type: "boolean",
                nullable: false,
                defaultValue: false);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "rules_unique",
                schema: "catalog",
                table: "characteristics");
        }
    }
}
