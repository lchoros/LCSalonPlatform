using System;
using Microsoft.EntityFrameworkCore.Migrations;
using NodaTime;

#nullable disable

namespace Salon.Data.Migrations
{
    /// <inheritdoc />
    public partial class ClientAccessLinks : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "client_access_links",
                schema: "salon",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    client_id = table.Column<Guid>(type: "uuid", nullable: false),
                    token_hash = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    kind = table.Column<int>(type: "integer", nullable: false),
                    created_at = table.Column<Instant>(type: "timestamp with time zone", nullable: false),
                    last_used_at = table.Column<Instant>(type: "timestamp with time zone", nullable: true),
                    expires_at = table.Column<Instant>(type: "timestamp with time zone", nullable: false),
                    revoked_at = table.Column<Instant>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_client_access_links", x => x.id);
                    table.ForeignKey(
                        name: "fk_client_access_links_clients_client_id",
                        column: x => x.client_id,
                        principalSchema: "salon",
                        principalTable: "clients",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "fk_client_access_links_tenants_tenant_id",
                        column: x => x.tenant_id,
                        principalSchema: "salon",
                        principalTable: "tenants",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "ix_client_access_links_client_created",
                schema: "salon",
                table: "client_access_links",
                columns: new[] { "tenant_id", "client_id", "created_at" });

            migrationBuilder.CreateIndex(
                name: "ix_client_access_links_client_id",
                schema: "salon",
                table: "client_access_links",
                column: "client_id");

            migrationBuilder.CreateIndex(
                name: "ix_client_access_links_tenant_id",
                schema: "salon",
                table: "client_access_links",
                column: "tenant_id");

            migrationBuilder.CreateIndex(
                name: "ux_client_access_links_token_hash",
                schema: "salon",
                table: "client_access_links",
                column: "token_hash",
                unique: true);

            // Tenant-owned (ADR 0002): the database itself keeps one salon's links from another (ADR 0113).
            RowLevelSecurity.Enable(migrationBuilder, "client_access_links");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            RowLevelSecurity.Disable(migrationBuilder, "client_access_links");

            migrationBuilder.DropTable(
                name: "client_access_links",
                schema: "salon");
        }
    }
}
