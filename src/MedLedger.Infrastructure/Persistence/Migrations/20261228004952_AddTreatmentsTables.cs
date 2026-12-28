using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MedLedger.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddTreatmentsTables : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "treatments",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "TEXT", nullable: false),
                    name = table.Column<string>(type: "TEXT", nullable: false),
                    fee = table.Column<long>(type: "INTEGER", nullable: false),
                    is_active = table.Column<bool>(type: "INTEGER", nullable: false, defaultValue: true),
                    created_at = table.Column<string>(type: "TEXT", nullable: false),
                    updated_at = table.Column<string>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_treatments", x => x.id);
                    table.CheckConstraint("chk_treatment_fee_nonneg", "fee >= 0");
                });

            migrationBuilder.CreateTable(
                name: "consultation_treatments",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "TEXT", nullable: false),
                    consultation_id = table.Column<Guid>(type: "TEXT", nullable: false),
                    treatment_id = table.Column<Guid>(type: "TEXT", nullable: true),
                    name_snapshot = table.Column<string>(type: "TEXT", nullable: false),
                    fee_snapshot = table.Column<long>(type: "INTEGER", nullable: false),
                    created_at = table.Column<string>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_consultation_treatments", x => x.id);
                    table.CheckConstraint("chk_ct_fee_nonneg", "fee_snapshot >= 0");
                    table.ForeignKey(
                        name: "FK_consultation_treatments_consultations_consultation_id",
                        column: x => x.consultation_id,
                        principalTable: "consultations",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_consultation_treatments_treatments_treatment_id",
                        column: x => x.treatment_id,
                        principalTable: "treatments",
                        principalColumn: "id",
                        onDelete: ReferentialAction.SetNull);
                });

            migrationBuilder.CreateIndex(
                name: "ix_consultation_treatments_consultation",
                table: "consultation_treatments",
                column: "consultation_id");

            migrationBuilder.CreateIndex(
                name: "ix_consultation_treatments_treatment",
                table: "consultation_treatments",
                column: "treatment_id");

            migrationBuilder.CreateIndex(
                name: "ux_treatments_name",
                table: "treatments",
                column: "name",
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "consultation_treatments");

            migrationBuilder.DropTable(
                name: "treatments");
        }
    }
}
