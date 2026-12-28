using System;
using Microsoft.EntityFrameworkCore.Migrations;
using NodaTime;

#nullable disable

namespace Salon.Data.Migrations
{
    /// <inheritdoc />
    public partial class ClientLogins : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "ck_phone_verifications_service_unless_client_portal",
                schema: "salon",
                table: "phone_verifications");

            migrationBuilder.CreateTable(
                name: "client_logins",
                schema: "salon",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    client_id = table.Column<Guid>(type: "uuid", nullable: false),
                    password_hash = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: false),
                    failed_count = table.Column<int>(type: "integer", nullable: false),
                    locked_out_until = table.Column<Instant>(type: "timestamp with time zone", nullable: true),
                    created_at = table.Column<Instant>(type: "timestamp with time zone", nullable: false),
                    updated_at = table.Column<Instant>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_client_logins", x => x.id);
                    table.ForeignKey(
                        name: "fk_client_logins_clients_client_id",
                        column: x => x.client_id,
                        principalSchema: "salon",
                        principalTable: "clients",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "fk_client_logins_tenants_tenant_id",
                        column: x => x.tenant_id,
                        principalSchema: "salon",
                        principalTable: "tenants",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.AddCheckConstraint(
                name: "ck_phone_verifications_service_unless_client_portal",
                schema: "salon",
                table: "phone_verifications",
                sql: "service_id IS NOT NULL OR purpose IN (3, 6)");

            migrationBuilder.CreateIndex(
                name: "ix_client_logins_tenant_id",
                schema: "salon",
                table: "client_logins",
                column: "tenant_id");

            migrationBuilder.CreateIndex(
                name: "ux_client_logins_client_id",
                schema: "salon",
                table: "client_logins",
                column: "client_id",
                unique: true);

            // Tenant-owned (ADR 0002): the database itself keeps one salon's passwords from another.
            RowLevelSecurity.Enable(migrationBuilder, "client_logins");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            RowLevelSecurity.Disable(migrationBuilder, "client_logins");

            migrationBuilder.DropTable(
                name: "client_logins",
                schema: "salon");

            // The codes of an account (purpose 6) carry no service and the old rule refuses them. They live ten minutes
            // and are deleted after a day; under forced row-level security a role that is not a superuser sees none of
            // them here and the rule below then refuses: switch Features:ClientPasswords off, wait a day, run this again.
            migrationBuilder.Sql("DELETE FROM salon.phone_verifications WHERE service_id IS NULL AND purpose = 6;");

            migrationBuilder.DropCheckConstraint(
                name: "ck_phone_verifications_service_unless_client_portal",
                schema: "salon",
                table: "phone_verifications");

            migrationBuilder.AddCheckConstraint(
                name: "ck_phone_verifications_service_unless_client_portal",
                schema: "salon",
                table: "phone_verifications",
                sql: "service_id IS NOT NULL OR purpose = 3");
        }
    }
}
