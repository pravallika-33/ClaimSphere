using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ClaimSphere.Api.Migrations
{
    /// <inheritdoc />
    public partial class EvidenceFindingsAndTypeCorrections : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "ClaimEvidenceExplanations");

            migrationBuilder.AddColumn<string>(
                name: "EvidenceFindingKey",
                table: "InformationRequests",
                type: "nvarchar(100)",
                maxLength: 100,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "WeatherJson",
                table: "Claims",
                type: "nvarchar(max)",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "ClaimEvidenceFindings",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    ClaimId = table.Column<int>(type: "int", nullable: false),
                    FindingKey = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                    Title = table.Column<string>(type: "nvarchar(300)", maxLength: 300, nullable: false),
                    MoneyAtStake = table.Column<bool>(type: "bit", nullable: false),
                    RaisedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                    ClosedAt = table.Column<DateTime>(type: "datetime2", nullable: true),
                    Outcome = table.Column<int>(type: "int", nullable: true),
                    Note = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true),
                    ClosedByEmployeeId = table.Column<int>(type: "int", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ClaimEvidenceFindings", x => x.Id);
                    table.ForeignKey(
                        name: "FK_ClaimEvidenceFindings_Claims_ClaimId",
                        column: x => x.ClaimId,
                        principalTable: "Claims",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_ClaimEvidenceFindings_Employees_ClosedByEmployeeId",
                        column: x => x.ClosedByEmployeeId,
                        principalTable: "Employees",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "ClaimIncidentTypeCorrections",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    ClaimId = table.Column<int>(type: "int", nullable: false),
                    FromType = table.Column<int>(type: "int", nullable: false),
                    ToType = table.Column<int>(type: "int", nullable: false),
                    FromCoverage = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                    ToCoverage = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                    CustomerVersionPaysMore = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: true),
                    Reason = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: false),
                    CorrectedByEmployeeId = table.Column<int>(type: "int", nullable: false),
                    CorrectedAt = table.Column<DateTime>(type: "datetime2", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ClaimIncidentTypeCorrections", x => x.Id);
                    table.ForeignKey(
                        name: "FK_ClaimIncidentTypeCorrections_Claims_ClaimId",
                        column: x => x.ClaimId,
                        principalTable: "Claims",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_ClaimIncidentTypeCorrections_Employees_CorrectedByEmployeeId",
                        column: x => x.CorrectedByEmployeeId,
                        principalTable: "Employees",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_ClaimEvidenceFindings_ClaimId_FindingKey",
                table: "ClaimEvidenceFindings",
                columns: new[] { "ClaimId", "FindingKey" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_ClaimEvidenceFindings_ClosedByEmployeeId",
                table: "ClaimEvidenceFindings",
                column: "ClosedByEmployeeId");

            migrationBuilder.CreateIndex(
                name: "IX_ClaimIncidentTypeCorrections_ClaimId",
                table: "ClaimIncidentTypeCorrections",
                column: "ClaimId");

            migrationBuilder.CreateIndex(
                name: "IX_ClaimIncidentTypeCorrections_CorrectedByEmployeeId",
                table: "ClaimIncidentTypeCorrections",
                column: "CorrectedByEmployeeId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "ClaimEvidenceFindings");

            migrationBuilder.DropTable(
                name: "ClaimIncidentTypeCorrections");

            migrationBuilder.DropColumn(
                name: "EvidenceFindingKey",
                table: "InformationRequests");

            migrationBuilder.DropColumn(
                name: "WeatherJson",
                table: "Claims");

            migrationBuilder.CreateTable(
                name: "ClaimEvidenceExplanations",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    ClaimId = table.Column<int>(type: "int", nullable: false),
                    ExplainedByEmployeeId = table.Column<int>(type: "int", nullable: false),
                    ExplainedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                    FindingKey = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                    Note = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: false),
                    Title = table.Column<string>(type: "nvarchar(300)", maxLength: 300, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ClaimEvidenceExplanations", x => x.Id);
                    table.ForeignKey(
                        name: "FK_ClaimEvidenceExplanations_Claims_ClaimId",
                        column: x => x.ClaimId,
                        principalTable: "Claims",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_ClaimEvidenceExplanations_Employees_ExplainedByEmployeeId",
                        column: x => x.ExplainedByEmployeeId,
                        principalTable: "Employees",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_ClaimEvidenceExplanations_ClaimId_FindingKey",
                table: "ClaimEvidenceExplanations",
                columns: new[] { "ClaimId", "FindingKey" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_ClaimEvidenceExplanations_ExplainedByEmployeeId",
                table: "ClaimEvidenceExplanations",
                column: "ExplainedByEmployeeId");
        }
    }
}
