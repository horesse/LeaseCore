using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace LeaseCore.Parties.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class UnitPaymentSettings : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "unit_payment_settings",
                schema: "parties",
                columns: table => new
                {
                    unit_id = table.Column<long>(type: "bigint", nullable: false),
                    recipient = table.Column<string>(type: "character varying(400)", maxLength: 400, nullable: false),
                    recipient_unp = table.Column<string>(type: "character varying(9)", maxLength: 9, nullable: false),
                    purpose_template = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: false),
                    methods = table.Column<string>(type: "jsonb", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_unit_payment_settings", x => x.unit_id);
                    table.ForeignKey(
                        name: "fk_unit_payment_settings_org_units_unit_id",
                        column: x => x.unit_id,
                        principalSchema: "parties",
                        principalTable: "org_units",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "unit_payment_settings",
                schema: "parties");
        }
    }
}
