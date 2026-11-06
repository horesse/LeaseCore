using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace LeaseCore.Informing.Persistence.Migrations;

/// <inheritdoc />
public partial class SettingsSignatureQuietHours : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<string>(
            name: "quiet_from",
            schema: "informing",
            table: "settings",
            type: "character varying(5)",
            maxLength: 5,
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "quiet_to",
            schema: "informing",
            table: "settings",
            type: "character varying(5)",
            maxLength: 5,
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "signature",
            schema: "informing",
            table: "settings",
            type: "character varying(1000)",
            maxLength: 1000,
            nullable: true);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropColumn(
            name: "quiet_from",
            schema: "informing",
            table: "settings");

        migrationBuilder.DropColumn(
            name: "quiet_to",
            schema: "informing",
            table: "settings");

        migrationBuilder.DropColumn(
            name: "signature",
            schema: "informing",
            table: "settings");
    }
}
