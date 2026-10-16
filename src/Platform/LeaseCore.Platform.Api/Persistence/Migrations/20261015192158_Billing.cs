using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace LeaseCore.Platform.Api.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class Billing : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("drop view catalog.leasecore_tenants");

            migrationBuilder.CreateSequence(
                name: "invoice_numbers",
                schema: "catalog");

            migrationBuilder.AddColumn<string>(
                name: "hold",
                schema: "catalog",
                table: "tenants",
                type: "jsonb",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "payer",
                schema: "catalog",
                table: "tenants",
                type: "jsonb",
                nullable: true);

            migrationBuilder.AddColumn<DateOnly>(
                name: "paying_since",
                schema: "catalog",
                table: "tenants",
                type: "date",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "plan_name",
                schema: "catalog",
                table: "tenants",
                type: "character varying(100)",
                maxLength: 100,
                nullable: false,
                defaultValue: "");

            migrationBuilder.AddColumn<string>(
                name: "quotas",
                schema: "catalog",
                table: "tenants",
                type: "jsonb",
                nullable: false,
                defaultValue: "[]");

            migrationBuilder.AddColumn<int>(
                name: "grace_days",
                schema: "catalog",
                table: "plans",
                type: "integer",
                nullable: false,
                defaultValue: 14);

            migrationBuilder.AddColumn<string>(
                name: "quotas",
                schema: "catalog",
                table: "plans",
                type: "jsonb",
                nullable: false,
                defaultValue: "[]");

            migrationBuilder.CreateTable(
                name: "charges",
                schema: "catalog",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    tenant_id = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                    kind = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    text = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: false),
                    amount = table.Column<decimal>(type: "numeric(12,2)", precision: 12, scale: 2, nullable: false),
                    at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    by = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    invoice_number = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_charges", x => x.id);
                    table.ForeignKey(
                        name: "fk_charges_tenants_tenant_id",
                        column: x => x.tenant_id,
                        principalSchema: "catalog",
                        principalTable: "tenants",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "invoices",
                schema: "catalog",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    number = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                    tenant_id = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                    period = table.Column<DateOnly>(type: "date", nullable: false),
                    net = table.Column<decimal>(type: "numeric(12,2)", precision: 12, scale: 2, nullable: false),
                    vat = table.Column<decimal>(type: "numeric(12,2)", precision: 12, scale: 2, nullable: false),
                    total = table.Column<decimal>(type: "numeric(12,2)", precision: 12, scale: 2, nullable: false),
                    issued_on = table.Column<DateOnly>(type: "date", nullable: false),
                    due_on = table.Column<DateOnly>(type: "date", nullable: false),
                    status = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    paid_on = table.Column<DateOnly>(type: "date", nullable: true),
                    reference = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    closed_by = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    payer = table.Column<string>(type: "jsonb", nullable: true),
                    lines = table.Column<string>(type: "jsonb", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_invoices", x => x.id);
                    table.ForeignKey(
                        name: "fk_invoices_tenants_tenant_id",
                        column: x => x.tenant_id,
                        principalSchema: "catalog",
                        principalTable: "tenants",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "usage",
                schema: "catalog",
                columns: table => new
                {
                    tenant_id = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                    month = table.Column<DateOnly>(type: "date", nullable: false),
                    measured_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    values = table.Column<string>(type: "jsonb", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_usage", x => new { x.tenant_id, x.month });
                    table.ForeignKey(
                        name: "fk_usage_tenants_tenant_id",
                        column: x => x.tenant_id,
                        principalSchema: "catalog",
                        principalTable: "tenants",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "ix_charges_tenant_id_invoice_number",
                schema: "catalog",
                table: "charges",
                columns: new[] { "tenant_id", "invoice_number" });

            migrationBuilder.CreateIndex(
                name: "ix_invoices_number",
                schema: "catalog",
                table: "invoices",
                column: "number",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_invoices_status",
                schema: "catalog",
                table: "invoices",
                column: "status");

            migrationBuilder.CreateIndex(
                name: "ix_invoices_tenant_id_period",
                schema: "catalog",
                table: "invoices",
                columns: new[] { "tenant_id", "period" },
                unique: true,
                filter: "status <> 'Void'");

            // LeaseCore reads the plan's name and limits and the overdue invoice of a company it stopped (X2).
            migrationBuilder.Sql("""
                create view catalog.leasecore_tenants as
                select id, name, status, reason, status_since as since, data_kept_until, features, cluster, database, bucket, demo,
                       plan_name as plan, quotas,
                       case when status in ('Grace', 'Suspended', 'Disabled') then hold end as unpaid_invoice
                from catalog.tenants
                where status <> 'Deleted'
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("drop view catalog.leasecore_tenants");

            migrationBuilder.DropTable(
                name: "charges",
                schema: "catalog");

            migrationBuilder.DropTable(
                name: "invoices",
                schema: "catalog");

            migrationBuilder.DropTable(
                name: "usage",
                schema: "catalog");

            migrationBuilder.DropColumn(
                name: "hold",
                schema: "catalog",
                table: "tenants");

            migrationBuilder.DropColumn(
                name: "payer",
                schema: "catalog",
                table: "tenants");

            migrationBuilder.DropColumn(
                name: "paying_since",
                schema: "catalog",
                table: "tenants");

            migrationBuilder.DropColumn(
                name: "plan_name",
                schema: "catalog",
                table: "tenants");

            migrationBuilder.DropColumn(
                name: "quotas",
                schema: "catalog",
                table: "tenants");

            migrationBuilder.DropColumn(
                name: "grace_days",
                schema: "catalog",
                table: "plans");

            migrationBuilder.DropColumn(
                name: "quotas",
                schema: "catalog",
                table: "plans");

            migrationBuilder.DropSequence(
                name: "invoice_numbers",
                schema: "catalog");

            migrationBuilder.Sql("""
                create view catalog.leasecore_tenants as
                select id, name, status, reason, status_since as since, data_kept_until, features, cluster, database, bucket, demo
                from catalog.tenants
                where status <> 'Deleted'
                """);
        }
    }
}
