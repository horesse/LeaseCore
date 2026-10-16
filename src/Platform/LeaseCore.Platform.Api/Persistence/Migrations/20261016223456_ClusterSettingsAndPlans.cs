using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace LeaseCore.Platform.Api.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class ClusterSettingsAndPlans : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "quota_extras",
                schema: "catalog",
                table: "tenants",
                type: "jsonb",
                nullable: false,
                defaultValue: "[]");

            migrationBuilder.AddColumn<bool>(
                name: "archived",
                schema: "catalog",
                table: "plans",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<string>(
                name: "connection_display",
                schema: "catalog",
                table: "clusters",
                type: "character varying(300)",
                maxLength: 300,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "sealed_connection",
                schema: "catalog",
                table: "clusters",
                type: "character varying(2000)",
                maxLength: 2000,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "settings",
                schema: "catalog",
                table: "clusters",
                type: "jsonb",
                nullable: false,
                defaultValue: "{}");

            // LeaseCore opens the connection entered in the registry with the shared key (PlatformCatalog.ClusterConnection).
            migrationBuilder.Sql("create view catalog.leasecore_clusters as select id, sealed_connection from catalog.clusters");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("drop view catalog.leasecore_clusters");

            migrationBuilder.DropColumn(
                name: "quota_extras",
                schema: "catalog",
                table: "tenants");

            migrationBuilder.DropColumn(
                name: "archived",
                schema: "catalog",
                table: "plans");

            migrationBuilder.DropColumn(
                name: "connection_display",
                schema: "catalog",
                table: "clusters");

            migrationBuilder.DropColumn(
                name: "sealed_connection",
                schema: "catalog",
                table: "clusters");

            migrationBuilder.DropColumn(
                name: "settings",
                schema: "catalog",
                table: "clusters");
        }
    }
}
