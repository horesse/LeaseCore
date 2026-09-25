using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace LeaseCore.Reference.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class Initial : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.EnsureSchema(
                name: "reference");

            migrationBuilder.CreateTable(
                name: "dictionaries",
                schema: "reference",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    code = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    is_system = table.Column<bool>(type: "boolean", nullable: false),
                    is_hierarchical = table.Column<bool>(type: "boolean", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_dictionaries", x => x.id);
                });

            // Hindsight 1.3.0 emits the history trigger right after the *_history table, so the source
            // table must exist first; EF orders self-referencing dictionary_entries after it by default.
            migrationBuilder.CreateTable(
                name: "dictionary_entries",
                schema: "reference",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    dictionary_id = table.Column<long>(type: "bigint", nullable: false),
                    code = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    name = table.Column<string>(type: "character varying(400)", maxLength: 400, nullable: false),
                    sort_order = table.Column<int>(type: "integer", nullable: false),
                    parent_id = table.Column<long>(type: "bigint", nullable: true),
                    valid_from = table.Column<DateOnly>(type: "date", nullable: false),
                    valid_to = table.Column<DateOnly>(type: "date", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_dictionary_entries", x => x.id);
                    table.ForeignKey(
                        name: "fk_dictionary_entries_dictionaries_dictionary_id",
                        column: x => x.dictionary_id,
                        principalSchema: "reference",
                        principalTable: "dictionaries",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_dictionary_entries_dictionary_entries_parent_id",
                        column: x => x.parent_id,
                        principalSchema: "reference",
                        principalTable: "dictionary_entries",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "dictionary_entries_history",
                schema: "reference",
                columns: table => new
                {
                    history_id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityAlwaysColumn),
                    changed_by = table.Column<string>(type: "text", nullable: true),
                    changed_by_name = table.Column<string>(type: "text", nullable: true),
                    code = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    correlation_id = table.Column<string>(type: "text", nullable: true),
                    dictionary_id = table.Column<long>(type: "bigint", nullable: true),
                    extra = table.Column<string>(type: "jsonb", nullable: true),
                    id = table.Column<long>(type: "bigint", nullable: true),
                    name = table.Column<string>(type: "character varying(400)", maxLength: 400, nullable: true),
                    operation = table.Column<short>(type: "smallint", nullable: false),
                    parent_id = table.Column<long>(type: "bigint", nullable: true),
                    reason = table.Column<string>(type: "text", nullable: true),
                    sort_order = table.Column<int>(type: "integer", nullable: true),
                    sys_from = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    sys_to = table.Column<DateTime>(type: "timestamp with time zone", nullable: false, defaultValueSql: "'infinity'::timestamp with time zone"),
                    valid_from = table.Column<DateOnly>(type: "date", nullable: true),
                    valid_to = table.Column<DateOnly>(type: "date", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_dictionary_entries_history", x => x.history_id);
                });

            migrationBuilder.CreateTable(
                name: "exchange_rates",
                schema: "reference",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    currency_code = table.Column<string>(type: "character(3)", fixedLength: true, maxLength: 3, nullable: false),
                    date = table.Column<DateOnly>(type: "date", nullable: false),
                    rate = table.Column<decimal>(type: "numeric(18,6)", precision: 18, scale: 6, nullable: false),
                    scale = table.Column<int>(type: "integer", nullable: false),
                    source = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_exchange_rates", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "exchange_rates_history",
                schema: "reference",
                columns: table => new
                {
                    history_id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityAlwaysColumn),
                    changed_by = table.Column<string>(type: "text", nullable: true),
                    changed_by_name = table.Column<string>(type: "text", nullable: true),
                    correlation_id = table.Column<string>(type: "text", nullable: true),
                    currency_code = table.Column<string>(type: "character varying(3)", maxLength: 3, nullable: true),
                    date = table.Column<DateOnly>(type: "date", nullable: true),
                    extra = table.Column<string>(type: "jsonb", nullable: true),
                    id = table.Column<long>(type: "bigint", nullable: true),
                    operation = table.Column<short>(type: "smallint", nullable: false),
                    rate = table.Column<decimal>(type: "numeric(18,6)", precision: 18, scale: 6, nullable: true),
                    reason = table.Column<string>(type: "text", nullable: true),
                    scale = table.Column<int>(type: "integer", nullable: true),
                    source = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: true),
                    sys_from = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    sys_to = table.Column<DateTime>(type: "timestamp with time zone", nullable: false, defaultValueSql: "'infinity'::timestamp with time zone")
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_exchange_rates_history", x => x.history_id);
                });

            migrationBuilder.CreateIndex(
                name: "ix_dictionaries_code",
                schema: "reference",
                table: "dictionaries",
                column: "code",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_dictionary_entries_dictionary_id_code_valid_from",
                schema: "reference",
                table: "dictionary_entries",
                columns: new[] { "dictionary_id", "code", "valid_from" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_dictionary_entries_parent_id",
                schema: "reference",
                table: "dictionary_entries",
                column: "parent_id");

            migrationBuilder.CreateIndex(
                name: "ix_dictionary_entries_history_id_sys_from",
                schema: "reference",
                table: "dictionary_entries_history",
                columns: new[] { "id", "sys_from" },
                descending: new[] { false, true });

            migrationBuilder.CreateIndex(
                name: "ix_exchange_rates_currency_code_date",
                schema: "reference",
                table: "exchange_rates",
                columns: new[] { "currency_code", "date" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_exchange_rates_history_id_sys_from",
                schema: "reference",
                table: "exchange_rates_history",
                columns: new[] { "id", "sys_from" },
                descending: new[] { false, true });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "dictionary_entries",
                schema: "reference");

            migrationBuilder.DropTable(
                name: "dictionary_entries_history",
                schema: "reference");

            migrationBuilder.DropTable(
                name: "exchange_rates",
                schema: "reference");

            migrationBuilder.DropTable(
                name: "exchange_rates_history",
                schema: "reference");

            migrationBuilder.DropTable(
                name: "dictionaries",
                schema: "reference");
        }
    }
}
