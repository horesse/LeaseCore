using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace LeaseCore.Reference.Persistence.Migrations;

/// <inheritdoc />
public partial class NsiRedesign : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<string>(
            name: "currency",
            schema: "reference",
            table: "rate_indexes",
            type: "character(3)",
            fixedLength: true,
            maxLength: 3,
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "basis",
            schema: "reference",
            table: "rate_index_values_history",
            type: "character varying(500)",
            maxLength: 500,
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "basis",
            schema: "reference",
            table: "rate_index_values",
            type: "character varying(500)",
            maxLength: 500,
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "entered_by",
            schema: "reference",
            table: "exchange_rates_history",
            type: "character varying(200)",
            maxLength: 200,
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "note",
            schema: "reference",
            table: "exchange_rates_history",
            type: "character varying(500)",
            maxLength: 500,
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "entered_by",
            schema: "reference",
            table: "exchange_rates",
            type: "character varying(200)",
            maxLength: 200,
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "note",
            schema: "reference",
            table: "exchange_rates",
            type: "character varying(500)",
            maxLength: 500,
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "attributes",
            schema: "reference",
            table: "dictionary_entries_history",
            type: "jsonb",
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "synonyms",
            schema: "reference",
            table: "dictionary_entries_history",
            type: "character varying(500)",
            maxLength: 500,
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "attributes",
            schema: "reference",
            table: "dictionary_entries",
            type: "jsonb",
            nullable: false,
            defaultValueSql: "'{}'::jsonb");

        migrationBuilder.AddColumn<string>(
            name: "synonyms",
            schema: "reference",
            table: "dictionary_entries",
            type: "character varying(500)",
            maxLength: 500,
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "fields",
            schema: "reference",
            table: "dictionaries",
            type: "jsonb",
            nullable: false,
            defaultValueSql: "'[]'::jsonb");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropColumn(
            name: "currency",
            schema: "reference",
            table: "rate_indexes");

        migrationBuilder.DropColumn(
            name: "basis",
            schema: "reference",
            table: "rate_index_values_history");

        migrationBuilder.DropColumn(
            name: "basis",
            schema: "reference",
            table: "rate_index_values");

        migrationBuilder.DropColumn(
            name: "entered_by",
            schema: "reference",
            table: "exchange_rates_history");

        migrationBuilder.DropColumn(
            name: "note",
            schema: "reference",
            table: "exchange_rates_history");

        migrationBuilder.DropColumn(
            name: "entered_by",
            schema: "reference",
            table: "exchange_rates");

        migrationBuilder.DropColumn(
            name: "note",
            schema: "reference",
            table: "exchange_rates");

        migrationBuilder.DropColumn(
            name: "attributes",
            schema: "reference",
            table: "dictionary_entries_history");

        migrationBuilder.DropColumn(
            name: "synonyms",
            schema: "reference",
            table: "dictionary_entries_history");

        migrationBuilder.DropColumn(
            name: "attributes",
            schema: "reference",
            table: "dictionary_entries");

        migrationBuilder.DropColumn(
            name: "synonyms",
            schema: "reference",
            table: "dictionary_entries");

        migrationBuilder.DropColumn(
            name: "fields",
            schema: "reference",
            table: "dictionaries");
    }
}
