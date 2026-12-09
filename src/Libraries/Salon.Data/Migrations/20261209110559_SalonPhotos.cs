using System;
using Microsoft.EntityFrameworkCore.Migrations;
using NodaTime;

#nullable disable

namespace Salon.Data.Migrations
{
    /// <inheritdoc />
    public partial class SalonPhotos : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "salon_photos",
                schema: "salon",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    content_type = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    bytes = table.Column<byte[]>(type: "bytea", nullable: false),
                    description = table.Column<string>(type: "character varying(150)", maxLength: 150, nullable: false),
                    sort_order = table.Column<int>(type: "integer", nullable: false),
                    updated_at = table.Column<Instant>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_salon_photos", x => x.id);
                    table.ForeignKey(
                        name: "fk_salon_photos_tenants_tenant_id",
                        column: x => x.tenant_id,
                        principalSchema: "salon",
                        principalTable: "tenants",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "ix_salon_photos_tenant_id",
                schema: "salon",
                table: "salon_photos",
                column: "tenant_id");

            migrationBuilder.CreateIndex(
                name: "ix_salon_photos_tenant_id_sort_order",
                schema: "salon",
                table: "salon_photos",
                columns: new[] { "tenant_id", "sort_order" });

            // Tenant-owned (ADR 0002): the database itself keeps one salon's photos from another.
            RowLevelSecurity.Enable(migrationBuilder, "salon_photos");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            RowLevelSecurity.Disable(migrationBuilder, "salon_photos");

            migrationBuilder.DropTable(
                name: "salon_photos",
                schema: "salon");
        }
    }
}
