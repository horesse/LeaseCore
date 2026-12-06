using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace LeaseCore.Parties.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class PrivacyPolicySettings : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "privacy_policy",
                schema: "parties",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false),
                    revision = table.Column<int>(type: "integer", nullable: false),
                    draft = table.Column<string>(type: "jsonb", nullable: true),
                    published = table.Column<string>(type: "jsonb", nullable: true),
                    published_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_privacy_policy", x => x.id);
                    table.CheckConstraint("ck_privacy_policy_singleton", "id = 1");
                });

            migrationBuilder.InsertData(
                schema: "parties",
                table: "privacy_policy",
                columns: new[] { "id", "draft", "published", "published_at", "revision" },
                values: new object[] { 1L, null, null, null, 0 });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "privacy_policy",
                schema: "parties");
        }
    }
}
