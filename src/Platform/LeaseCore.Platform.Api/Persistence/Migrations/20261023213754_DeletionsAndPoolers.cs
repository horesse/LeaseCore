using System;
using System.Collections.Generic;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace LeaseCore.Platform.Api.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class DeletionsAndPoolers : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "keep_until",
                schema: "catalog",
                table: "moves",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "purged_at",
                schema: "catalog",
                table: "moves",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "pooler",
                schema: "catalog",
                table: "clusters",
                type: "character varying(260)",
                maxLength: 260,
                nullable: true);

            migrationBuilder.CreateTable(
                name: "deletions",
                schema: "catalog",
                columns: table => new
                {
                    id = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                    step = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    why = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: false),
                    error = table.Column<string>(type: "character varying(4000)", maxLength: 4000, nullable: true),
                    retries = table.Column<int>(type: "integer", nullable: false),
                    databases = table.Column<List<string>>(type: "text[]", nullable: false),
                    accounts = table.Column<int>(type: "integer", nullable: false),
                    started_by = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    started_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    finished_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    version = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_deletions", x => x.id);
                    table.ForeignKey(
                        name: "fk_deletions_tenants_id",
                        column: x => x.id,
                        principalSchema: "catalog",
                        principalTable: "tenants",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            // The moves finished before this release keep their source as long as a new one would (Backups:KeepDays, 7).
            migrationBuilder.Sql("update catalog.moves set keep_until = coalesce(finished_at, updated_at) + interval '7 days' where step = 'Done'");

            // LeaseCore reaches the companies through the pool entered in the registry (PlatformCatalog.ClusterPooler).
            migrationBuilder.Sql("create or replace view catalog.leasecore_clusters as select id, sealed_connection, pooler from catalog.clusters");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("drop view catalog.leasecore_clusters");
            migrationBuilder.Sql("create view catalog.leasecore_clusters as select id, sealed_connection from catalog.clusters");

            migrationBuilder.DropTable(
                name: "deletions",
                schema: "catalog");

            migrationBuilder.DropColumn(
                name: "keep_until",
                schema: "catalog",
                table: "moves");

            migrationBuilder.DropColumn(
                name: "purged_at",
                schema: "catalog",
                table: "moves");

            migrationBuilder.DropColumn(
                name: "pooler",
                schema: "catalog",
                table: "clusters");
        }
    }
}
