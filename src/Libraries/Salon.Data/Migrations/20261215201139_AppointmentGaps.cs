using Microsoft.EntityFrameworkCore.Migrations;
using NodaTime;

#nullable disable

namespace Salon.Data.Migrations
{
    /// <inheritdoc />
    public partial class AppointmentGaps : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Instant>(
                name: "gap_start_at",
                schema: "salon",
                table: "appointments",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<Instant>(
                name: "gap_end_at",
                schema: "salon",
                table: "appointments",
                type: "timestamp with time zone",
                nullable: true);

            // ADR 0135: the double-booking rule moves from the whole visit to its staff time — the visit minus its
            // processing gap. A visit may now sit inside another's gap; two visits may not overlap in their active
            // parts. The rule stays in the database, so every write path is covered.
            migrationBuilder.Sql(
                """
                ALTER TABLE salon.appointments DROP CONSTRAINT ex_appointments_staff_time;

                ALTER TABLE salon.appointments
                    ADD CONSTRAINT ex_appointments_staff_time
                    EXCLUDE USING gist (
                      staff_member_id WITH =,
                      tstzmultirange(
                        tstzrange(start_at, coalesce(gap_start_at, end_at), '[)'),
                        tstzrange(coalesce(gap_end_at, end_at), end_at, '[)')) WITH &&)
                    WHERE (status IN (1, 2, 3));
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // Rollback note (ADR 0135): putting the old whole-visit rule back only succeeds while no visit sits
            // inside another's gap. Find them first — these are the pairs the old rule would refuse:
            //
            //   SELECT a.id, a.start_at, a.end_at
            //   FROM salon.appointments a
            //   WHERE a.status IN (1, 2, 3)
            //     AND EXISTS (
            //       SELECT 1
            //       FROM salon.appointments b
            //       WHERE b.id <> a.id
            //         AND b.status IN (1, 2, 3)
            //         AND b.staff_member_id = a.staff_member_id
            //         AND tstzrange(a.start_at, a.end_at, '[)') && tstzrange(b.start_at, b.end_at, '[)'));
            //
            // Cancel or move those visits, then run this migration's Down.
            migrationBuilder.Sql(
                """
                ALTER TABLE salon.appointments DROP CONSTRAINT ex_appointments_staff_time;

                ALTER TABLE salon.appointments
                    ADD CONSTRAINT ex_appointments_staff_time
                    EXCLUDE USING gist (staff_member_id WITH =, tstzrange(start_at, end_at, '[)') WITH &&)
                    WHERE (status IN (1, 2, 3));
                """);

            migrationBuilder.DropColumn(
                name: "gap_end_at",
                schema: "salon",
                table: "appointments");

            migrationBuilder.DropColumn(
                name: "gap_start_at",
                schema: "salon",
                table: "appointments");
        }
    }
}