using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace LeaseCore.Platform.Api.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class DataSites : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "files",
                schema: "catalog",
                table: "moves",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<bool>(
                name: "replicated",
                schema: "catalog",
                table: "moves",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<string>(
                name: "sealed_search",
                schema: "catalog",
                table: "clusters",
                type: "character varying(2000)",
                maxLength: 2000,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "sealed_storage",
                schema: "catalog",
                table: "clusters",
                type: "character varying(2000)",
                maxLength: 2000,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "search_display",
                schema: "catalog",
                table: "clusters",
                type: "character varying(260)",
                maxLength: 260,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "storage_display",
                schema: "catalog",
                table: "clusters",
                type: "character varying(260)",
                maxLength: 260,
                nullable: true);

            // LeaseCore puts the companies' files and index at the places entered in the registry (PlatformCatalog.ClusterSites).
            migrationBuilder.Sql("create or replace view catalog.leasecore_clusters as select id, sealed_connection, pooler, sealed_storage, sealed_search from catalog.clusters");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("drop view catalog.leasecore_clusters");
            migrationBuilder.Sql("create view catalog.leasecore_clusters as select id, sealed_connection, pooler from catalog.clusters");

            migrationBuilder.DropColumn(
                name: "files",
                schema: "catalog",
                table: "moves");

            migrationBuilder.DropColumn(
                name: "replicated",
                schema: "catalog",
                table: "moves");

            migrationBuilder.DropColumn(
                name: "sealed_search",
                schema: "catalog",
                table: "clusters");

            migrationBuilder.DropColumn(
                name: "sealed_storage",
                schema: "catalog",
                table: "clusters");

            migrationBuilder.DropColumn(
                name: "search_display",
                schema: "catalog",
                table: "clusters");

            migrationBuilder.DropColumn(
                name: "storage_display",
                schema: "catalog",
                table: "clusters");
        }
    }
}
