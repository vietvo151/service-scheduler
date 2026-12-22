using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ServiceScheduler.Api.Common.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AppointmentOverlapConstraints : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AlterDatabase()
                .Annotation("Npgsql:PostgresExtension:btree_gist", ",,");

            migrationBuilder.CreateIndex(
                name: "ux_appointments_created_by_idempotency_key",
                table: "appointments",
                columns: new[] { "created_by", "idempotency_key" },
                unique: true);

            migrationBuilder.AddCheckConstraint(
                name: "ck_appointments_end_after_start",
                table: "appointments",
                sql: "end_utc > start_utc");

            // A new status that should free capacity must change the WHERE filter below (docs/DESIGN.md section 11).
            migrationBuilder.Sql("ALTER TABLE appointments ADD CONSTRAINT ex_appointments_technician_overlap EXCLUDE USING gist (technician_id WITH =, tstzrange(start_utc, end_utc, '[)') WITH &&) WHERE (status <> 'Cancelled');");
            migrationBuilder.Sql("ALTER TABLE appointments ADD CONSTRAINT ex_appointments_bay_overlap EXCLUDE USING gist (bay_id WITH =, tstzrange(start_utc, end_utc, '[)') WITH &&) WHERE (status <> 'Cancelled');");
            migrationBuilder.Sql("ALTER TABLE appointments ADD CONSTRAINT ex_appointments_vehicle_overlap EXCLUDE USING gist (vehicle_id WITH =, tstzrange(start_utc, end_utc, '[)') WITH &&) WHERE (status <> 'Cancelled');");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("ALTER TABLE appointments DROP CONSTRAINT ex_appointments_vehicle_overlap;");
            migrationBuilder.Sql("ALTER TABLE appointments DROP CONSTRAINT ex_appointments_bay_overlap;");
            migrationBuilder.Sql("ALTER TABLE appointments DROP CONSTRAINT ex_appointments_technician_overlap;");

            migrationBuilder.DropIndex(
                name: "ux_appointments_created_by_idempotency_key",
                table: "appointments");

            migrationBuilder.DropCheckConstraint(
                name: "ck_appointments_end_after_start",
                table: "appointments");

            migrationBuilder.AlterDatabase()
                .OldAnnotation("Npgsql:PostgresExtension:btree_gist", ",,");
        }
    }
}