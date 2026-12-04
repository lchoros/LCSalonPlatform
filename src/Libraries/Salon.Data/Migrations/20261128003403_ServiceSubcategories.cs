using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Salon.Data.Migrations
{
    /// <inheritdoc />
    public partial class ServiceSubcategories : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "ix_service_categories_tenant_id_name",
                schema: "salon",
                table: "service_categories");

            migrationBuilder.AddColumn<Guid>(
                name: "parent_id",
                schema: "salon",
                table: "service_categories",
                type: "uuid",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "ix_service_categories_parent_id",
                schema: "salon",
                table: "service_categories",
                column: "parent_id");

            migrationBuilder.CreateIndex(
                name: "ix_service_categories_tenant_id_parent_id_name",
                schema: "salon",
                table: "service_categories",
                columns: new[] { "tenant_id", "parent_id", "name" },
                unique: true)
                .Annotation("Npgsql:NullsDistinct", false);

            migrationBuilder.AddCheckConstraint(
                name: "ck_service_categories_not_own_parent",
                schema: "salon",
                table: "service_categories",
                sql: "parent_id IS NULL OR parent_id <> id");

            migrationBuilder.AddForeignKey(
                name: "fk_service_categories_service_categories_parent_id",
                schema: "salon",
                table: "service_categories",
                column: "parent_id",
                principalSchema: "salon",
                principalTable: "service_categories",
                principalColumn: "id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "fk_service_categories_service_categories_parent_id",
                schema: "salon",
                table: "service_categories");

            migrationBuilder.DropIndex(
                name: "ix_service_categories_parent_id",
                schema: "salon",
                table: "service_categories");

            migrationBuilder.DropIndex(
                name: "ix_service_categories_tenant_id_parent_id_name",
                schema: "salon",
                table: "service_categories");

            migrationBuilder.DropCheckConstraint(
                name: "ck_service_categories_not_own_parent",
                schema: "salon",
                table: "service_categories");

            migrationBuilder.DropColumn(
                name: "parent_id",
                schema: "salon",
                table: "service_categories");

            migrationBuilder.CreateIndex(
                name: "ix_service_categories_tenant_id_name",
                schema: "salon",
                table: "service_categories",
                columns: new[] { "tenant_id", "name" },
                unique: true);
        }
    }
}
