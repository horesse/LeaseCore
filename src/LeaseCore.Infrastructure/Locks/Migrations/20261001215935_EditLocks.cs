using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace LeaseCore.Infrastructure.Locks.Migrations
{
    /// <inheritdoc />
    public partial class EditLocks : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.EnsureSchema(
                name: "locks");

            migrationBuilder.CreateTable(
                name: "edit_locks",
                schema: "locks",
                columns: table => new
                {
                    resource = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    holder_id = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    holder_name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    acquired_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    expires_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_edit_locks", x => x.resource);
                });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "edit_locks",
                schema: "locks");
        }
    }
}
