using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace LeaseCore.Platform.Api.Persistence.Migrations;

/// <summary>The company's own PostgreSQL role (docs/multitenancy.md, «Роль на компанию»), in the catalog and in LeaseCore's view of it.</summary>
public partial class TenantRoles : Migration
{
    private const string View =
        """
        create or replace view catalog.leasecore_tenants as
        select id, name, status, reason, status_since as since, data_kept_until, features, cluster, database, bucket, demo,
               plan_name as plan, quotas,
               case when status in ('Grace', 'Suspended', 'Disabled') then hold end as unpaid_invoice,
               maintenance{0}
        from catalog.tenants
        where status <> 'Deleted'
        """;

    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<string>(
            name: "role",
            schema: "catalog",
            table: "tenants",
            type: "character varying(63)",
            maxLength: 63,
            nullable: true);

        migrationBuilder.Sql(string.Format(System.Globalization.CultureInfo.InvariantCulture, View, ", role"));
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("drop view catalog.leasecore_tenants");
        migrationBuilder.Sql(string.Format(System.Globalization.CultureInfo.InvariantCulture, View, string.Empty).Replace("create or replace view", "create view", StringComparison.Ordinal));

        migrationBuilder.DropColumn(
            name: "role",
            schema: "catalog",
            table: "tenants");
    }
}
