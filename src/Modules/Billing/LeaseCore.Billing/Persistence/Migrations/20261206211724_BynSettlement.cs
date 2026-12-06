using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace LeaseCore.Billing.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class BynSettlement : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "byn_settlement",
                schema: "billing",
                table: "accounts",
                type: "boolean",
                nullable: false,
                defaultValue: false);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "byn_settlement",
                schema: "billing",
                table: "accounts");
        }
    }
}
