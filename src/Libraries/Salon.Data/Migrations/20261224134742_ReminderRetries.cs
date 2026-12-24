using Microsoft.EntityFrameworkCore.Migrations;
using NodaTime;

#nullable disable

namespace Salon.Data.Migrations
{
    /// <inheritdoc />
    public partial class ReminderRetries : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "attempts",
                schema: "salon",
                table: "appointment_reminders",
                type: "integer",
                nullable: false,
                defaultValue: 1);

            migrationBuilder.AddColumn<int>(
                name: "owed",
                schema: "salon",
                table: "appointment_reminders",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<Instant>(
                name: "retried_at",
                schema: "salon",
                table: "appointment_reminders",
                type: "timestamp with time zone",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "attempts",
                schema: "salon",
                table: "appointment_reminders");

            migrationBuilder.DropColumn(
                name: "owed",
                schema: "salon",
                table: "appointment_reminders");

            migrationBuilder.DropColumn(
                name: "retried_at",
                schema: "salon",
                table: "appointment_reminders");
        }
    }
}
