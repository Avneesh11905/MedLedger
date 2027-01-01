using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MedLedger.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddConsultationVisitType : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "visit_type",
                table: "consultations",
                type: "TEXT",
                nullable: false,
                defaultValue: "FIRST_VISIT");

            migrationBuilder.AddColumn<Guid>(
                name: "follow_up_of_consultation_id",
                table: "consultations",
                type: "TEXT",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "ix_consultations_follow_up_of",
                table: "consultations",
                column: "follow_up_of_consultation_id");

            migrationBuilder.AddCheckConstraint(
                name: "chk_consult_visit_type",
                table: "consultations",
                sql: "visit_type IN ('FIRST_VISIT', 'FOLLOW_UP')");

            migrationBuilder.AddForeignKey(
                name: "FK_consultations_consultations_follow_up_of_consultation_id",
                table: "consultations",
                column: "follow_up_of_consultation_id",
                principalTable: "consultations",
                principalColumn: "id",
                onDelete: ReferentialAction.SetNull);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_consultations_consultations_follow_up_of_consultation_id",
                table: "consultations");

            migrationBuilder.DropCheckConstraint(
                name: "chk_consult_visit_type",
                table: "consultations");

            migrationBuilder.DropIndex(
                name: "ix_consultations_follow_up_of",
                table: "consultations");

            migrationBuilder.DropColumn(
                name: "follow_up_of_consultation_id",
                table: "consultations");

            migrationBuilder.DropColumn(
                name: "visit_type",
                table: "consultations");
        }
    }
}
