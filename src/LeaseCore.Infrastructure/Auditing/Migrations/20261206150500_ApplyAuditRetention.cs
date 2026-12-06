using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace LeaseCore.Infrastructure.Auditing.Migrations;

[DbContext(typeof(AuditDbContext))]
[Migration("20261206150500_ApplyAuditRetention")]
public sealed class ApplyAuditRetention : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("""
            create or replace function audit.entries_are_append_only() returns trigger language plpgsql as $$
            begin
                if tg_op = 'UPDATE' then
                    if (to_jsonb(new) - 'owner_unit_path') = (to_jsonb(old) - 'owner_unit_path') then
                        return new;
                    end if;
                elsif current_setting('leasecore.audit_maintenance', true) = 'on'
                    and current_user::regrole = (select relowner from pg_catalog.pg_class where oid = tg_relid) then
                    return old;
                end if;
                raise exception 'Audit entry % cannot be changed or deleted', old.id using errcode = 'restrict_violation';
            end
            $$;

            create function audit.delete_expired_entries(cutoff timestamptz, batch_size integer) returns integer
                language plpgsql security definer set search_path = pg_catalog, audit as $$
            declare
                removed integer;
            begin
                if cutoff is null or cutoff >= now() or batch_size is null or batch_size not between 1 and 500 then
                    raise exception 'Invalid audit retention cutoff or batch size' using errcode = 'invalid_parameter_value';
                end if;
                perform set_config('leasecore.audit_maintenance', 'on', true);
                delete from audit.entries where id in (
                    select id from audit.entries where occurred_at < cutoff
                    order by occurred_at, id limit batch_size for update skip locked
                );
                get diagnostics removed = row_count;
                perform set_config('leasecore.audit_maintenance', 'off', true);
                return removed;
            end
            $$;
            revoke all on function audit.delete_expired_entries(timestamptz, integer) from public;
            """);
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("""
            drop function audit.delete_expired_entries(timestamptz, integer);
            create or replace function audit.entries_are_append_only() returns trigger language plpgsql as $$
            begin
                if tg_op = 'UPDATE' and (to_jsonb(new) - 'owner_unit_path') = (to_jsonb(old) - 'owner_unit_path') then
                    return new;
                end if;
                raise exception 'Audit entry % cannot be changed or deleted', old.id using errcode = 'restrict_violation';
            end
            $$;
            """);
    }
}
