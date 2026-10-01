using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace LeaseCore.Products.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class ProductPaymentSettings : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "product_payment_settings",
                schema: "products",
                columns: table => new
                {
                    product_id = table.Column<long>(type: "bigint", nullable: false),
                    disabled_uses = table.Column<string>(type: "jsonb", nullable: false),
                    extras = table.Column<string>(type: "jsonb", nullable: false),
                    foreign_currency = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_product_payment_settings", x => x.product_id);
                    table.ForeignKey(
                        name: "fk_product_payment_settings_products_product_id",
                        column: x => x.product_id,
                        principalSchema: "products",
                        principalTable: "products",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "product_payment_settings",
                schema: "products");
        }
    }
}
