using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace LeaseCore.Infrastructure.Auditing.Migrations
{
    /// <inheritdoc />
    public partial class OwnerPathFollowsUnitMoves : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // ORG-11: an entry follows its unit when the unit moves in the tree; everything else stays append-only.
            migrationBuilder.Sql("""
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

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                create or replace function audit.entries_are_append_only() returns trigger language plpgsql as $$
                begin
                    raise exception 'Audit entry % cannot be changed or deleted', old.id using errcode = 'restrict_violation';
                end
                $$;
                """);
        }
    }
}
