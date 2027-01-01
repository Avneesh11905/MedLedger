using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MedLedger.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddAppointmentVisitType : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "visit_type",
                table: "appointments",
                type: "TEXT",
                nullable: false,
                defaultValue: "FIRST_VISIT");

            migrationBuilder.AddColumn<Guid>(
                name: "follow_up_of_consultation_id",
                table: "appointments",
                type: "TEXT",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "ix_appointments_follow_up_of",
                table: "appointments",
                column: "follow_up_of_consultation_id");

            migrationBuilder.AddCheckConstraint(
                name: "chk_appt_visit_type",
                table: "appointments",
                sql: "visit_type IN ('FIRST_VISIT', 'FOLLOW_UP')");

            migrationBuilder.AddForeignKey(
                name: "FK_appointments_consultations_follow_up_of_consultation_id",
                table: "appointments",
                column: "follow_up_of_consultation_id",
                principalTable: "consultations",
                principalColumn: "id",
                onDelete: ReferentialAction.SetNull);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_appointments_consultations_follow_up_of_consultation_id",
                table: "appointments");

            migrationBuilder.DropCheckConstraint(
                name: "chk_appt_visit_type",
                table: "appointments");

            migrationBuilder.DropIndex(
                name: "ix_appointments_follow_up_of",
                table: "appointments");

            migrationBuilder.DropColumn(
                name: "follow_up_of_consultation_id",
                table: "appointments");

            migrationBuilder.DropColumn(
                name: "visit_type",
                table: "appointments");
        }
    }
}
