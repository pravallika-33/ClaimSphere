using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ClaimSphere.Api.Migrations
{
    /// <inheritdoc />
    public partial class AddClaimDraft : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "ClaimDrafts",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    CustomerId = table.Column<int>(type: "int", nullable: false),
                    PolicyId = table.Column<int>(type: "int", nullable: true),
                    IncidentType = table.Column<int>(type: "int", nullable: true),
                    IncidentTypeLabel = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    IncidentDescription = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    IncidentDate = table.Column<DateOnly>(type: "date", nullable: true),
                    IncidentTime = table.Column<TimeOnly>(type: "time", nullable: true),
                    Street = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    City = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    State = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    Zip = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    SelectedCoverageIds = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    EstimatedLossAmount = table.Column<decimal>(type: "decimal(18,2)", nullable: true),
                    PoliceReportStatus = table.Column<int>(type: "int", nullable: true),
                    CurrentStep = table.Column<int>(type: "int", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "datetime2", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ClaimDrafts", x => x.Id);
                    table.ForeignKey(
                        name: "FK_ClaimDrafts_Customers_CustomerId",
                        column: x => x.CustomerId,
                        principalTable: "Customers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "ClaimDraftDocuments",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    ClaimDraftId = table.Column<int>(type: "int", nullable: false),
                    DocumentType = table.Column<int>(type: "int", nullable: false),
                    FileName = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    StoragePath = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    UploadedAt = table.Column<DateTime>(type: "datetime2", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ClaimDraftDocuments", x => x.Id);
                    table.ForeignKey(
                        name: "FK_ClaimDraftDocuments_ClaimDrafts_ClaimDraftId",
                        column: x => x.ClaimDraftId,
                        principalTable: "ClaimDrafts",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_ClaimDraftDocuments_ClaimDraftId",
                table: "ClaimDraftDocuments",
                column: "ClaimDraftId");

            migrationBuilder.CreateIndex(
                name: "IX_ClaimDrafts_CustomerId",
                table: "ClaimDrafts",
                column: "CustomerId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "ClaimDraftDocuments");

            migrationBuilder.DropTable(
                name: "ClaimDrafts");
        }
    }
}
