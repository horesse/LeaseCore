using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace LeaseCore.Catalog.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AssetOperationsConfiguration : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "operations",
                schema: "catalog",
                table: "asset_schema_versions",
                type: "jsonb",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "operations",
                schema: "catalog",
                table: "asset_schema_versions");
        }
    }
}
