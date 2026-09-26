using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace LeaseCore.Billing.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class Initial : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.EnsureSchema(
                name: "billing");

            migrationBuilder.AlterDatabase()
                .Annotation("Npgsql:PostgresExtension:ltree", ",,");

            migrationBuilder.CreateTable(
                name: "accounts",
                schema: "billing",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    contract_id = table.Column<long>(type: "bigint", nullable: false),
                    contract_number = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: false),
                    client_id = table.Column<long>(type: "bigint", nullable: false),
                    client_name = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: false),
                    client_unp = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: true),
                    currency = table.Column<string>(type: "character varying(3)", maxLength: 3, nullable: false),
                    revision_id = table.Column<long>(type: "bigint", nullable: false),
                    opened_on = table.Column<DateOnly>(type: "date", nullable: false),
                    exchange_rate_markup_percent = table.Column<decimal>(type: "numeric", nullable: false),
                    strategy = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                    penalty_rate_per_day = table.Column<decimal>(type: "numeric", nullable: false),
                    reconciled_through = table.Column<DateOnly>(type: "date", nullable: true),
                    overdue = table.Column<decimal>(type: "numeric", nullable: false),
                    overdue_since = table.Column<DateOnly>(type: "date", nullable: true),
                    advance = table.Column<decimal>(type: "numeric", nullable: false),
                    opened_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    owner_unit_id = table.Column<long>(type: "bigint", nullable: false),
                    owner_unit_path = table.Column<string>(type: "ltree", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_accounts", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "charges",
                schema: "billing",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    account_id = table.Column<long>(type: "bigint", nullable: false),
                    revision_id = table.Column<long>(type: "bigint", nullable: true),
                    kind = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    number = table.Column<int>(type: "integer", nullable: false),
                    due_date = table.Column<DateOnly>(type: "date", nullable: false),
                    amount = table.Column<decimal>(type: "numeric", nullable: false),
                    principal = table.Column<decimal>(type: "numeric", nullable: true),
                    income = table.Column<decimal>(type: "numeric", nullable: true),
                    vat = table.Column<decimal>(type: "numeric", nullable: true),
                    penalty_base = table.Column<decimal>(type: "numeric", nullable: true),
                    penalty_rate = table.Column<decimal>(type: "numeric", nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    cancelled_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_charges", x => x.id);
                    table.ForeignKey(
                        name: "fk_charges_accounts_account_id",
                        column: x => x.account_id,
                        principalSchema: "billing",
                        principalTable: "accounts",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "payments",
                schema: "billing",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    source = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    statement_file = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: true),
                    external_id = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    value_date = table.Column<DateOnly>(type: "date", nullable: false),
                    amount = table.Column<decimal>(type: "numeric", nullable: false),
                    currency = table.Column<string>(type: "character varying(3)", maxLength: 3, nullable: false),
                    payer_name = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: false),
                    payer_unp = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: true),
                    purpose = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: false),
                    document_number = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: true),
                    account_id = table.Column<long>(type: "bigint", nullable: true),
                    contract_id = table.Column<long>(type: "bigint", nullable: true),
                    contract_number = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: true),
                    matched_by = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: true),
                    target_charge_id = table.Column<long>(type: "bigint", nullable: true),
                    contract_currency = table.Column<string>(type: "character varying(3)", maxLength: 3, nullable: true),
                    contract_amount = table.Column<decimal>(type: "numeric", nullable: true),
                    payment_rate = table.Column<decimal>(type: "numeric(18,8)", precision: 18, scale: 8, nullable: true),
                    contract_rate = table.Column<decimal>(type: "numeric(18,8)", precision: 18, scale: 8, nullable: true),
                    rate_date = table.Column<DateOnly>(type: "date", nullable: true),
                    byn_amount = table.Column<decimal>(type: "numeric", nullable: true),
                    allocated = table.Column<decimal>(type: "numeric", nullable: false),
                    state = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    created_by_name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    reversed_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    reversed_by_name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    reversal_reason = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    owner_unit_id = table.Column<long>(type: "bigint", nullable: false),
                    owner_unit_path = table.Column<string>(type: "ltree", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_payments", x => x.id);
                    table.ForeignKey(
                        name: "fk_payments_accounts_account_id",
                        column: x => x.account_id,
                        principalSchema: "billing",
                        principalTable: "accounts",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "allocations",
                schema: "billing",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    account_id = table.Column<long>(type: "bigint", nullable: false),
                    payment_id = table.Column<long>(type: "bigint", nullable: false),
                    charge_id = table.Column<long>(type: "bigint", nullable: false),
                    date = table.Column<DateOnly>(type: "date", nullable: false),
                    amount = table.Column<decimal>(type: "numeric", nullable: false),
                    payment_amount = table.Column<decimal>(type: "numeric", nullable: false),
                    payment_currency = table.Column<string>(type: "character varying(3)", maxLength: 3, nullable: false),
                    rate = table.Column<decimal>(type: "numeric(28,12)", precision: 28, scale: 12, nullable: false),
                    from_advance = table.Column<bool>(type: "boolean", nullable: false),
                    reverses = table.Column<long>(type: "bigint", nullable: true),
                    reason = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_allocations", x => x.id);
                    table.ForeignKey(
                        name: "fk_allocations_accounts_account_id",
                        column: x => x.account_id,
                        principalSchema: "billing",
                        principalTable: "accounts",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_allocations_allocations_reverses",
                        column: x => x.reverses,
                        principalSchema: "billing",
                        principalTable: "allocations",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_allocations_charges_charge_id",
                        column: x => x.charge_id,
                        principalSchema: "billing",
                        principalTable: "charges",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_allocations_payments_payment_id",
                        column: x => x.payment_id,
                        principalSchema: "billing",
                        principalTable: "payments",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "ix_accounts_client_unp",
                schema: "billing",
                table: "accounts",
                column: "client_unp");

            migrationBuilder.CreateIndex(
                name: "ix_accounts_contract_id",
                schema: "billing",
                table: "accounts",
                column: "contract_id",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_accounts_contract_number",
                schema: "billing",
                table: "accounts",
                column: "contract_number",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_accounts_owner_unit_path",
                schema: "billing",
                table: "accounts",
                column: "owner_unit_path")
                .Annotation("Npgsql:IndexMethod", "gist");

            migrationBuilder.CreateIndex(
                name: "ix_allocations_account_id_date",
                schema: "billing",
                table: "allocations",
                columns: new[] { "account_id", "date" });

            migrationBuilder.CreateIndex(
                name: "ix_allocations_charge_id",
                schema: "billing",
                table: "allocations",
                column: "charge_id");

            migrationBuilder.CreateIndex(
                name: "ix_allocations_payment_id",
                schema: "billing",
                table: "allocations",
                column: "payment_id");

            migrationBuilder.CreateIndex(
                name: "ix_allocations_reverses",
                schema: "billing",
                table: "allocations",
                column: "reverses",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_charges_account_id_due_date",
                schema: "billing",
                table: "charges",
                columns: new[] { "account_id", "due_date" });

            migrationBuilder.CreateIndex(
                name: "ix_charges_account_id_due_date1",
                schema: "billing",
                table: "charges",
                columns: new[] { "account_id", "due_date" },
                unique: true,
                filter: "kind = 'Penalty' and cancelled_at is null");

            migrationBuilder.CreateIndex(
                name: "ix_charges_account_id_revision_id_kind_number",
                schema: "billing",
                table: "charges",
                columns: new[] { "account_id", "revision_id", "kind", "number" },
                unique: true,
                filter: "revision_id is not null");

            migrationBuilder.CreateIndex(
                name: "ix_payments_account_id",
                schema: "billing",
                table: "payments",
                column: "account_id");

            migrationBuilder.CreateIndex(
                name: "ix_payments_external_id",
                schema: "billing",
                table: "payments",
                column: "external_id",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_payments_owner_unit_path",
                schema: "billing",
                table: "payments",
                column: "owner_unit_path")
                .Annotation("Npgsql:IndexMethod", "gist");

            migrationBuilder.CreateIndex(
                name: "ix_payments_state",
                schema: "billing",
                table: "payments",
                column: "state");

            migrationBuilder.CreateIndex(
                name: "ix_payments_value_date",
                schema: "billing",
                table: "payments",
                column: "value_date");

            // PAY-7: allocations are append-only; a reversal is a new row.
            migrationBuilder.Sql("""
                create function billing.allocations_are_append_only() returns trigger language plpgsql as $$
                begin
                    raise exception 'Allocation % of payment % cannot be changed or deleted: reverse it with a new row', old.id, old.payment_id
                        using errcode = 'restrict_violation';
                end
                $$;
                create trigger allocations_are_append_only before update or delete on billing.allocations
                    for each row execute function billing.allocations_are_append_only();
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("drop trigger allocations_are_append_only on billing.allocations; drop function billing.allocations_are_append_only();");

            migrationBuilder.DropTable(
                name: "allocations",
                schema: "billing");

            migrationBuilder.DropTable(
                name: "charges",
                schema: "billing");

            migrationBuilder.DropTable(
                name: "payments",
                schema: "billing");

            migrationBuilder.DropTable(
                name: "accounts",
                schema: "billing");
        }
    }
}
