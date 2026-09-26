using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace LeaseCore.Contracts.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class Day9 : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<long[]>(
                name: "partner_ids",
                schema: "contracts",
                table: "contracts",
                type: "bigint[]",
                nullable: false,
                defaultValue: new long[0]);

            migrationBuilder.CreateTable(
                name: "printed_documents",
                schema: "contracts",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    contract_id = table.Column<long>(type: "bigint", nullable: false),
                    revision_id = table.Column<long>(type: "bigint", nullable: false),
                    revision_number = table.Column<int>(type: "integer", nullable: false),
                    type = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                    template_id = table.Column<long>(type: "bigint", nullable: false),
                    template_name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    for_partner = table.Column<bool>(type: "boolean", nullable: false),
                    masked = table.Column<bool>(type: "boolean", nullable: false),
                    file_name = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: false),
                    size = table.Column<long>(type: "bigint", nullable: false),
                    storage_key = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    printed_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    printed_by = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    printed_by_name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_printed_documents", x => x.id);
                    table.ForeignKey(
                        name: "fk_printed_documents_contracts_contract_id",
                        column: x => x.contract_id,
                        principalSchema: "contracts",
                        principalTable: "contracts",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_printed_documents_revisions_revision_id",
                        column: x => x.revision_id,
                        principalSchema: "contracts",
                        principalTable: "revisions",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "ix_contracts_partner_ids",
                schema: "contracts",
                table: "contracts",
                column: "partner_ids")
                .Annotation("Npgsql:IndexMethod", "gin");

            migrationBuilder.CreateIndex(
                name: "ix_printed_documents_contract_id",
                schema: "contracts",
                table: "printed_documents",
                column: "contract_id");

            migrationBuilder.CreateIndex(
                name: "ix_printed_documents_revision_id",
                schema: "contracts",
                table: "printed_documents",
                column: "revision_id");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "printed_documents",
                schema: "contracts");

            migrationBuilder.DropIndex(
                name: "ix_contracts_partner_ids",
                schema: "contracts",
                table: "contracts");

            migrationBuilder.DropColumn(
                name: "partner_ids",
                schema: "contracts",
                table: "contracts");
        }
    }
}
