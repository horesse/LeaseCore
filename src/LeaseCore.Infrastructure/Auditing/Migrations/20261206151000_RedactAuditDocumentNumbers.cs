using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace LeaseCore.Infrastructure.Auditing.Migrations;

[DbContext(typeof(AuditDbContext))]
[Migration("20261206151000_RedactAuditDocumentNumbers")]
public sealed class RedactAuditDocumentNumbers : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("""
            create function audit.redact_document_number(changes jsonb) returns jsonb
                language sql immutable strict as $$
                select coalesce(jsonb_agg(
                    case when field->>'field' = 'Person.DocumentNumber'
                        then field || '{"old":null,"new":null,"opaque":true}'::jsonb
                        else field end order by ordinal
                ), '[]'::jsonb)
                from jsonb_array_elements(changes) with ordinality as fields(field, ordinal)
                $$;

            create function audit.redact_document_on_insert() returns trigger
                language plpgsql as $$
                begin
                    new.changes := audit.redact_document_number(new.changes);
                    return new;
                end
                $$;

            create trigger redact_document_on_insert before insert on audit.entries for each row
                when (new.changes @> '[{"field":"Person.DocumentNumber"}]'::jsonb)
                execute function audit.redact_document_on_insert();

            alter table audit.entries disable trigger entries_are_append_only;
            update audit.entries set changes = audit.redact_document_number(changes)
            where changes @> '[{"field":"Person.DocumentNumber"}]'::jsonb;
            alter table audit.entries enable trigger entries_are_append_only;
            """);
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("""
            drop trigger redact_document_on_insert on audit.entries;
            drop function audit.redact_document_on_insert();
            drop function audit.redact_document_number(jsonb);
            """);
    }
}
