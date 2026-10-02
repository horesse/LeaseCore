using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace LeaseCore.Parties.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class ClientDirectory : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // ORG-13: the clients as every employee may see them. Only these columns leave the parties table: a person
            // is shown by surname and initials, the compliance decision as passed or not.
            migrationBuilder.Sql("""
                create view parties.client_directory as
                select p.id,
                       p.kind,
                       case when p.kind = 'Individual'
                            then p.person_last_name || ' ' || left(p.person_first_name, 1) || '.'
                                 || coalesce(' ' || left(p.person_middle_name, 1) || '.', '')
                            else p.display_name
                       end as name,
                       p.unp,
                       p.compliance = 'Approved' as checks_passed,
                       cardinality(p.partner_ids) > 0 as via_partner,
                       p.owner_unit_id as unit_id,
                       p.owner_unit_path::text as unit_path
                from parties.parties p
                where p.roles @> '[{"kind": "Client"}]'::jsonb
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("drop view parties.client_directory");
        }
    }
}
