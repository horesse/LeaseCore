using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace LeaseCore.Billing.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class LedgerReplays : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "replays",
                schema: "billing",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    account_id = table.Column<long>(type: "bigint", nullable: false),
                    cause = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    revision_id = table.Column<long>(type: "bigint", nullable: true),
                    revision_number = table.Column<int>(type: "integer", nullable: true),
                    payment_id = table.Column<long>(type: "bigint", nullable: true),
                    from = table.Column<DateOnly>(type: "date", nullable: false),
                    through = table.Column<DateOnly>(type: "date", nullable: false),
                    charges_annulled = table.Column<int>(type: "integer", nullable: false),
                    charges_added = table.Column<int>(type: "integer", nullable: false),
                    allocations_reversed = table.Column<int>(type: "integer", nullable: false),
                    amount_reversed = table.Column<decimal>(type: "numeric", nullable: false),
                    allocations_made = table.Column<int>(type: "integer", nullable: false),
                    amount_allocated = table.Column<decimal>(type: "numeric", nullable: false),
                    penalties_annulled = table.Column<int>(type: "integer", nullable: false),
                    penalties_accrued = table.Column<int>(type: "integer", nullable: false),
                    overdue_before = table.Column<decimal>(type: "numeric", nullable: false),
                    overdue_after = table.Column<decimal>(type: "numeric", nullable: false),
                    advance_before = table.Column<decimal>(type: "numeric", nullable: false),
                    advance_after = table.Column<decimal>(type: "numeric", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_replays", x => x.id);
                    table.ForeignKey(
                        name: "fk_replays_accounts_account_id",
                        column: x => x.account_id,
                        principalSchema: "billing",
                        principalTable: "accounts",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "ix_replays_account_id",
                schema: "billing",
                table: "replays",
                column: "account_id");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "replays",
                schema: "billing");
        }
    }
}
