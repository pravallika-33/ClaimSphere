using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ClaimSphere.Api.Migrations
{
    /// <inheritdoc />
    public partial class Lob4bHomeClaims : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "HomeAnswersJson",
                table: "ClaimDrafts",
                type: "nvarchar(max)",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "EmployeeSpecialties",
                columns: table => new
                {
                    EmployeeId = table.Column<int>(type: "int", nullable: false),
                    Family = table.Column<int>(type: "int", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_EmployeeSpecialties", x => new { x.EmployeeId, x.Family });
                    table.ForeignKey(
                        name: "FK_EmployeeSpecialties_Employees_EmployeeId",
                        column: x => x.EmployeeId,
                        principalTable: "Employees",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "PropertyClaimDetails",
                columns: table => new
                {
                    ClaimId = table.Column<int>(type: "int", nullable: false),
                    InsuredPropertyId = table.Column<int>(type: "int", nullable: false),
                    HouseDamaged = table.Column<bool>(type: "bit", nullable: false),
                    OtherStructuresDamaged = table.Column<bool>(type: "bit", nullable: false),
                    BelongingsDamaged = table.Column<bool>(type: "bit", nullable: false),
                    StayedElsewhere = table.Column<bool>(type: "bit", nullable: false),
                    StayedElsewhereSince = table.Column<DateOnly>(type: "date", nullable: true),
                    SafeToLiveIn = table.Column<bool>(type: "bit", nullable: true),
                    FireDepartmentCalled = table.Column<bool>(type: "bit", nullable: false),
                    FireReportNumber = table.Column<string>(type: "nvarchar(60)", maxLength: 60, nullable: true),
                    HomeWasVacant = table.Column<bool>(type: "bit", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PropertyClaimDetails", x => x.ClaimId);
                    table.ForeignKey(
                        name: "FK_PropertyClaimDetails_Claims_ClaimId",
                        column: x => x.ClaimId,
                        principalTable: "Claims",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_PropertyClaimDetails_InsuredProperties_InsuredPropertyId",
                        column: x => x.InsuredPropertyId,
                        principalTable: "InsuredProperties",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_PropertyClaimDetails_InsuredPropertyId",
                table: "PropertyClaimDetails",
                column: "InsuredPropertyId");

            // Specialties for the existing adjusters (Family: 0 = Auto, 1 = Property): Sam (Senior) handles
            // home claims, Dana (Junior) both, everyone else cars as before. Same as the demo seed.
            migrationBuilder.Sql("""
                INSERT INTO EmployeeSpecialties (EmployeeId, Family)
                SELECT e.Id, 0 FROM Employees e
                WHERE e.Role = 0 AND e.IsSystem = 0 AND e.Email <> 'sam@test.com';

                INSERT INTO EmployeeSpecialties (EmployeeId, Family)
                SELECT e.Id, 1 FROM Employees e
                WHERE e.Role = 0 AND e.IsSystem = 0 AND e.Email IN ('sam@test.com', 'dana@test.com');
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "EmployeeSpecialties");

            migrationBuilder.DropTable(
                name: "PropertyClaimDetails");

            migrationBuilder.DropColumn(
                name: "HomeAnswersJson",
                table: "ClaimDrafts");
        }
    }
}
