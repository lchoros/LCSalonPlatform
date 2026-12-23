using System;
using Microsoft.EntityFrameworkCore.Migrations;
using NodaTime;

#nullable disable

namespace Salon.Data.Migrations
{
    /// <inheritdoc />
    public partial class StaffLoginLinks : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "staff_login_links",
                schema: "salon",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    user_id = table.Column<Guid>(type: "uuid", nullable: false),
                    token_hash = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    purpose = table.Column<int>(type: "integer", nullable: false),
                    created_at = table.Column<Instant>(type: "timestamp with time zone", nullable: false),
                    expires_at = table.Column<Instant>(type: "timestamp with time zone", nullable: false),
                    used_at = table.Column<Instant>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_staff_login_links", x => x.id);
                    table.ForeignKey(
                        name: "fk_staff_login_links_tenants_tenant_id",
                        column: x => x.tenant_id,
                        principalSchema: "salon",
                        principalTable: "tenants",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_staff_login_links_users_user_id",
                        column: x => x.user_id,
                        principalSchema: "salon",
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "ix_staff_login_links_tenant_id",
                schema: "salon",
                table: "staff_login_links",
                column: "tenant_id");

            migrationBuilder.CreateIndex(
                name: "ix_staff_login_links_user_created",
                schema: "salon",
                table: "staff_login_links",
                columns: new[] { "tenant_id", "user_id", "created_at" });

            migrationBuilder.CreateIndex(
                name: "ix_staff_login_links_user_id",
                schema: "salon",
                table: "staff_login_links",
                column: "user_id");

            migrationBuilder.CreateIndex(
                name: "ux_staff_login_links_token_hash",
                schema: "salon",
                table: "staff_login_links",
                column: "token_hash",
                unique: true);

            // Tenant-owned (ADR 0002): the database itself keeps one salon's links from another.
            RowLevelSecurity.Enable(migrationBuilder, "staff_login_links");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            RowLevelSecurity.Disable(migrationBuilder, "staff_login_links");

            migrationBuilder.DropTable(
                name: "staff_login_links",
                schema: "salon");
        }
    }
}
