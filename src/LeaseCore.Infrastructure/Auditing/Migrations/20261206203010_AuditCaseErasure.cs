using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace LeaseCore.Infrastructure.Auditing.Migrations;

[DbContext(typeof(AuditDbContext))]
[Migration("20261206203010_AuditCaseErasure")]
public sealed class AuditCaseErasure : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("""
            create function audit.delete_party_entries(party bigint, request bigint) returns integer
                language plpgsql security definer set search_path = pg_catalog, audit as $$
            declare
                approved_cutoff timestamptz;
                removed integer;
            begin
                select copies_erased_at into approved_cutoff from parties.privacy_requests
                    where id = request and party_id = party and closed_at is null and kind in ('Erasure', 'Withdrawal');
                if approved_cutoff is null then
                    raise exception 'A recorded copy erasure decision is required' using errcode = 'restrict_violation';
                end if;
                perform set_config('leasecore.audit_maintenance', 'on', true);
                delete from audit.entries
                    where root_entity = 'parties.Party' and root_id = party and occurred_at <= approved_cutoff;
                get diagnostics removed = row_count;
                perform set_config('leasecore.audit_maintenance', 'off', true);
                return removed;
            end
            $$;
            revoke all on function audit.delete_party_entries(bigint, bigint) from public;
            """);
    }

    protected override void Down(MigrationBuilder migrationBuilder) =>
        migrationBuilder.Sql("drop function audit.delete_party_entries(bigint, bigint);");
}
