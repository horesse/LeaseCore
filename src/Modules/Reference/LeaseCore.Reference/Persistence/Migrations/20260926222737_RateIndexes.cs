using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace LeaseCore.Reference.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class RateIndexes : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "rate_index_values_history",
                schema: "reference",
                columns: table => new
                {
                    history_id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityAlwaysColumn),
                    changed_by = table.Column<string>(type: "text", nullable: true),
                    changed_by_name = table.Column<string>(type: "text", nullable: true),
                    correlation_id = table.Column<string>(type: "text", nullable: true),
                    date = table.Column<DateOnly>(type: "date", nullable: true),
                    extra = table.Column<string>(type: "jsonb", nullable: true),
                    id = table.Column<long>(type: "bigint", nullable: true),
                    index_id = table.Column<long>(type: "bigint", nullable: true),
                    operation = table.Column<short>(type: "smallint", nullable: false),
                    reason = table.Column<string>(type: "text", nullable: true),
                    sys_from = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    sys_to = table.Column<DateTime>(type: "timestamp with time zone", nullable: false, defaultValueSql: "'infinity'::timestamp with time zone"),
                    value = table.Column<decimal>(type: "numeric(9,4)", precision: 9, scale: 4, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_rate_index_values_history", x => x.history_id);
                });

            migrationBuilder.CreateTable(
                name: "rate_indexes",
                schema: "reference",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    code = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_rate_indexes", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "rate_index_values",
                schema: "reference",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    index_id = table.Column<long>(type: "bigint", nullable: false),
                    date = table.Column<DateOnly>(type: "date", nullable: false),
                    value = table.Column<decimal>(type: "numeric(9,4)", precision: 9, scale: 4, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_rate_index_values", x => x.id);
                    table.ForeignKey(
                        name: "fk_rate_index_values_rate_indexes_index_id",
                        column: x => x.index_id,
                        principalSchema: "reference",
                        principalTable: "rate_indexes",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "ix_rate_index_values_index_id_date",
                schema: "reference",
                table: "rate_index_values",
                columns: new[] { "index_id", "date" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_rate_index_values_history_id_sys_from",
                schema: "reference",
                table: "rate_index_values_history",
                columns: new[] { "id", "sys_from" },
                descending: new[] { false, true });

            migrationBuilder.CreateIndex(
                name: "ix_rate_indexes_code",
                schema: "reference",
                table: "rate_indexes",
                column: "code",
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "rate_index_values",
                schema: "reference");

            migrationBuilder.DropTable(
                name: "rate_index_values_history",
                schema: "reference");

            migrationBuilder.DropTable(
                name: "rate_indexes",
                schema: "reference");
        }
    }
}
