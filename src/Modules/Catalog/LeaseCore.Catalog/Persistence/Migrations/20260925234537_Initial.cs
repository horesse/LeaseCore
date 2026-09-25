using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace LeaseCore.Catalog.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class Initial : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.EnsureSchema(
                name: "catalog");

            migrationBuilder.CreateTable(
                name: "asset_types",
                schema: "catalog",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    code = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    parent_id = table.Column<long>(type: "bigint", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_asset_types", x => x.id);
                    table.ForeignKey(
                        name: "fk_asset_types_asset_types_parent_id",
                        column: x => x.parent_id,
                        principalSchema: "catalog",
                        principalTable: "asset_types",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "characteristics",
                schema: "catalog",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    code = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    type = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    dictionary_code = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    unit = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: true),
                    hint = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    is_sensitive = table.Column<bool>(type: "boolean", nullable: false),
                    is_in_use = table.Column<bool>(type: "boolean", nullable: false),
                    is_archived = table.Column<bool>(type: "boolean", nullable: false),
                    rules_max = table.Column<decimal>(type: "numeric(28,10)", precision: 28, scale: 10, nullable: true),
                    rules_max_length = table.Column<int>(type: "integer", nullable: true),
                    rules_min = table.Column<decimal>(type: "numeric(28,10)", precision: 28, scale: 10, nullable: true),
                    rules_min_length = table.Column<int>(type: "integer", nullable: true),
                    rules_pattern = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    rules_scale = table.Column<int>(type: "integer", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_characteristics", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "asset_schema_versions",
                schema: "catalog",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    asset_type_id = table.Column<long>(type: "bigint", nullable: false),
                    number = table.Column<int>(type: "integer", nullable: false),
                    status = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    published_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    items = table.Column<string>(type: "jsonb", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_asset_schema_versions", x => x.id);
                    table.ForeignKey(
                        name: "fk_asset_schema_versions_asset_types_asset_type_id",
                        column: x => x.asset_type_id,
                        principalSchema: "catalog",
                        principalTable: "asset_types",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "ix_asset_schema_versions_asset_type_id_number",
                schema: "catalog",
                table: "asset_schema_versions",
                columns: new[] { "asset_type_id", "number" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_asset_schema_versions_one_draft",
                schema: "catalog",
                table: "asset_schema_versions",
                column: "asset_type_id",
                unique: true,
                filter: "status = 'Draft'");

            migrationBuilder.CreateIndex(
                name: "ix_asset_types_code",
                schema: "catalog",
                table: "asset_types",
                column: "code",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_asset_types_parent_id",
                schema: "catalog",
                table: "asset_types",
                column: "parent_id");

            migrationBuilder.CreateIndex(
                name: "ix_characteristics_code",
                schema: "catalog",
                table: "characteristics",
                column: "code",
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "asset_schema_versions",
                schema: "catalog");

            migrationBuilder.DropTable(
                name: "characteristics",
                schema: "catalog");

            migrationBuilder.DropTable(
                name: "asset_types",
                schema: "catalog");
        }
    }
}
