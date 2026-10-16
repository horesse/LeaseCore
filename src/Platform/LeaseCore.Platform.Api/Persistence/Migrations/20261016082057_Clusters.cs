using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace LeaseCore.Platform.Api.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class Clusters : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("drop view catalog.leasecore_tenants");

            migrationBuilder.AddColumn<string>(
                name: "maintenance",
                schema: "catalog",
                table: "tenants",
                type: "text",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "clusters",
                schema: "catalog",
                columns: table => new
                {
                    id = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: false),
                    name = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    tier = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    location = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    disk_gb = table.Column<int>(type: "integer", nullable: true),
                    max_databases = table.Column<int>(type: "integer", nullable: false),
                    accepts_tenants = table.Column<bool>(type: "boolean", nullable: false),
                    note = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_clusters", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "moves",
                schema: "catalog",
                columns: table => new
                {
                    id = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: false),
                    tenant_id = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                    from_cluster = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: false),
                    to_cluster = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: false),
                    database = table.Column<string>(type: "character varying(63)", maxLength: 63, nullable: false),
                    step = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    error = table.Column<string>(type: "character varying(4000)", maxLength: 4000, nullable: true),
                    retries = table.Column<int>(type: "integer", nullable: false),
                    copied = table.Column<int>(type: "integer", nullable: false),
                    tables = table.Column<int>(type: "integer", nullable: false),
                    frozen_at = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: true),
                    started_by = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    started_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    finished_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    version = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_moves", x => x.id);
                    table.ForeignKey(
                        name: "fk_moves_tenants_tenant_id",
                        column: x => x.tenant_id,
                        principalSchema: "catalog",
                        principalTable: "tenants",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "ix_tenants_cluster",
                schema: "catalog",
                table: "tenants",
                column: "cluster");

            migrationBuilder.CreateIndex(
                name: "ix_moves_tenant_id_started_at",
                schema: "catalog",
                table: "moves",
                columns: new[] { "tenant_id", "started_at" });

            // The clusters the companies already use become the registry's first rows: shared, as before the registry.
            migrationBuilder.Sql("""
                insert into catalog.clusters (id, name, tier, max_databases, accepts_tenants, created_at, created_by)
                select distinct cluster, case when cluster = 'shared' then 'Общий кластер' else cluster end, 'Shared', 40, true, now(), 'migration'
                from catalog.tenants
                on conflict do nothing
                """);

            migrationBuilder.AddForeignKey(
                name: "fk_tenants_clusters_cluster",
                schema: "catalog",
                table: "tenants",
                column: "cluster",
                principalSchema: "catalog",
                principalTable: "clusters",
                principalColumn: "id",
                onDelete: ReferentialAction.Restrict);

            // LeaseCore reads the maintenance of a company (a move between clusters, docs/operations.md).
            migrationBuilder.Sql("""
                create view catalog.leasecore_tenants as
                select id, name, status, reason, status_since as since, data_kept_until, features, cluster, database, bucket, demo,
                       plan_name as plan, quotas,
                       case when status in ('Grace', 'Suspended', 'Disabled') then hold end as unpaid_invoice,
                       maintenance
                from catalog.tenants
                where status <> 'Deleted'
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("drop view catalog.leasecore_tenants");

            migrationBuilder.DropForeignKey(
                name: "fk_tenants_clusters_cluster",
                schema: "catalog",
                table: "tenants");

            migrationBuilder.DropTable(
                name: "clusters",
                schema: "catalog");

            migrationBuilder.DropTable(
                name: "moves",
                schema: "catalog");

            migrationBuilder.DropIndex(
                name: "ix_tenants_cluster",
                schema: "catalog",
                table: "tenants");

            migrationBuilder.DropColumn(
                name: "maintenance",
                schema: "catalog",
                table: "tenants");

            migrationBuilder.Sql("""
                create view catalog.leasecore_tenants as
                select id, name, status, reason, status_since as since, data_kept_until, features, cluster, database, bucket, demo,
                       plan_name as plan, quotas,
                       case when status in ('Grace', 'Suspended', 'Disabled') then hold end as unpaid_invoice
                from catalog.tenants
                where status <> 'Deleted'
                """);
        }
    }
}
