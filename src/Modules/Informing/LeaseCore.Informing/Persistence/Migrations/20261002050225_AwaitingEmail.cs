using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace LeaseCore.Informing.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AwaitingEmail : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "await_email_days",
                schema: "informing",
                table: "settings",
                type: "integer",
                nullable: false,
                defaultValue: 7);

            migrationBuilder.AddColumn<bool>(
                name: "awaiting_email",
                schema: "informing",
                table: "letters",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            // Letters already skipped for want of an e-mail wait for one too.
            migrationBuilder.Sql(
                "update informing.letters set awaiting_email = true where status = 'Skipped' and reason = 'у клиента нет адреса электронной почты';");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "await_email_days",
                schema: "informing",
                table: "settings");

            migrationBuilder.DropColumn(
                name: "awaiting_email",
                schema: "informing",
                table: "letters");
        }
    }
}
