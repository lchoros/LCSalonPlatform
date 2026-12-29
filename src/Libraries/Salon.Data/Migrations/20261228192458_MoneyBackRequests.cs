using System;
using Microsoft.EntityFrameworkCore.Migrations;
using NodaTime;

#nullable disable

namespace Salon.Data.Migrations
{
    /// <inheritdoc />
    public partial class MoneyBackRequests : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "cancelled_late",
                schema: "salon",
                table: "appointments",
                type: "boolean",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "money_back_requests",
                schema: "salon",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    appointment_id = table.Column<Guid>(type: "uuid", nullable: false),
                    asked_at = table.Column<Instant>(type: "timestamp with time zone", nullable: false),
                    reason = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: true),
                    kept_at = table.Column<Instant>(type: "timestamp with time zone", nullable: true),
                    kept_by_user_id = table.Column<Guid>(type: "uuid", nullable: true),
                    kept_note = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_money_back_requests", x => x.id);
                    table.ForeignKey(
                        name: "fk_money_back_requests_appointments_appointment_id",
                        column: x => x.appointment_id,
                        principalSchema: "salon",
                        principalTable: "appointments",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "fk_money_back_requests_tenants_tenant_id",
                        column: x => x.tenant_id,
                        principalSchema: "salon",
                        principalTable: "tenants",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "ix_money_back_requests_tenant_id",
                schema: "salon",
                table: "money_back_requests",
                column: "tenant_id");

            migrationBuilder.CreateIndex(
                name: "ux_money_back_requests_appointment_id",
                schema: "salon",
                table: "money_back_requests",
                column: "appointment_id",
                unique: true);

            // Tenant-owned (ADR 0002): the database itself keeps one salon's requests from another.
            RowLevelSecurity.Enable(migrationBuilder, "money_back_requests");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            RowLevelSecurity.Disable(migrationBuilder, "money_back_requests");

            migrationBuilder.DropTable(
                name: "money_back_requests",
                schema: "salon");

            migrationBuilder.DropColumn(
                name: "cancelled_late",
                schema: "salon",
                table: "appointments");
        }
    }
}
