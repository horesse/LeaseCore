using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace LeaseCore.Infrastructure.Auditing.Migrations;

/// <inheritdoc />
public partial class SignInsAndAddresses : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<string>(
            name: "account",
            schema: "audit",
            table: "entries",
            type: "character varying(64)",
            maxLength: 64,
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "ip_address",
            schema: "audit",
            table: "entries",
            type: "character varying(64)",
            maxLength: 64,
            nullable: true);

        migrationBuilder.CreateIndex(
            name: "ix_entries_account_occurred_at",
            schema: "audit",
            table: "entries",
            columns: new[] { "account", "occurred_at" },
            filter: "account IS NOT NULL");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropIndex(
            name: "ix_entries_account_occurred_at",
            schema: "audit",
            table: "entries");

        migrationBuilder.DropColumn(
            name: "account",
            schema: "audit",
            table: "entries");

        migrationBuilder.DropColumn(
            name: "ip_address",
            schema: "audit",
            table: "entries");
    }
}
