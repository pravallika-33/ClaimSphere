using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ClaimSphere.Api.Migrations
{
    /// <inheritdoc />
    public partial class AddClaimEvaluationLineItems : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "ClaimEvaluations",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    ClaimId = table.Column<int>(type: "int", nullable: false),
                    ClaimCoverageId = table.Column<int>(type: "int", nullable: false),
                    Version = table.Column<int>(type: "int", nullable: false),
                    Status = table.Column<int>(type: "int", nullable: false),
                    EstimateTotal = table.Column<decimal>(type: "decimal(18,2)", nullable: false),
                    SupportedLossAmount = table.Column<decimal>(type: "decimal(18,2)", nullable: false),
                    AfterDeductible = table.Column<decimal>(type: "decimal(18,2)", nullable: true),
                    LimitApplied = table.Column<bool>(type: "bit", nullable: true),
                    PayableAmount = table.Column<decimal>(type: "decimal(18,2)", nullable: true),
                    IsPotentialTotalLoss = table.Column<bool>(type: "bit", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                    CreatedByEmployeeId = table.Column<int>(type: "int", nullable: false),
                    FinalizedAt = table.Column<DateTime>(type: "datetime2", nullable: true),
                    FinalizedByEmployeeId = table.Column<int>(type: "int", nullable: true),
                    StaleAt = table.Column<DateTime>(type: "datetime2", nullable: true),
                    StaleReason = table.Column<string>(type: "nvarchar(max)", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ClaimEvaluations", x => x.Id);
                    table.ForeignKey(
                        name: "FK_ClaimEvaluations_ClaimCoverages_ClaimCoverageId",
                        column: x => x.ClaimCoverageId,
                        principalTable: "ClaimCoverages",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_ClaimEvaluations_Claims_ClaimId",
                        column: x => x.ClaimId,
                        principalTable: "Claims",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_ClaimEvaluations_Employees_CreatedByEmployeeId",
                        column: x => x.CreatedByEmployeeId,
                        principalTable: "Employees",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_ClaimEvaluations_Employees_FinalizedByEmployeeId",
                        column: x => x.FinalizedByEmployeeId,
                        principalTable: "Employees",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "EvaluationLineItems",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    ClaimEvaluationId = table.Column<int>(type: "int", nullable: false),
                    SourceClaimDocumentId = table.Column<int>(type: "int", nullable: true),
                    SourceDocumentAnalysisId = table.Column<int>(type: "int", nullable: true),
                    Description = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    RepairCategory = table.Column<int>(type: "int", nullable: true),
                    EstimatedAmount = table.Column<decimal>(type: "decimal(18,2)", nullable: false),
                    BenchmarkAmount = table.Column<decimal>(type: "decimal(18,2)", nullable: true),
                    SystemSuggestedAmount = table.Column<decimal>(type: "decimal(18,2)", nullable: true),
                    Status = table.Column<int>(type: "int", nullable: false),
                    SupportedAmount = table.Column<decimal>(type: "decimal(18,2)", nullable: true),
                    Reason = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    IsOverride = table.Column<bool>(type: "bit", nullable: false),
                    OverrideReason = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    CreatedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "datetime2", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_EvaluationLineItems", x => x.Id);
                    table.ForeignKey(
                        name: "FK_EvaluationLineItems_ClaimDocuments_SourceClaimDocumentId",
                        column: x => x.SourceClaimDocumentId,
                        principalTable: "ClaimDocuments",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_EvaluationLineItems_ClaimEvaluations_ClaimEvaluationId",
                        column: x => x.ClaimEvaluationId,
                        principalTable: "ClaimEvaluations",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_ClaimEvaluations_ClaimCoverageId_Version",
                table: "ClaimEvaluations",
                columns: new[] { "ClaimCoverageId", "Version" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_ClaimEvaluations_ClaimId",
                table: "ClaimEvaluations",
                column: "ClaimId");

            migrationBuilder.CreateIndex(
                name: "IX_ClaimEvaluations_CreatedByEmployeeId",
                table: "ClaimEvaluations",
                column: "CreatedByEmployeeId");

            migrationBuilder.CreateIndex(
                name: "IX_ClaimEvaluations_FinalizedByEmployeeId",
                table: "ClaimEvaluations",
                column: "FinalizedByEmployeeId");

            migrationBuilder.CreateIndex(
                name: "IX_EvaluationLineItems_ClaimEvaluationId",
                table: "EvaluationLineItems",
                column: "ClaimEvaluationId");

            migrationBuilder.CreateIndex(
                name: "IX_EvaluationLineItems_SourceClaimDocumentId",
                table: "EvaluationLineItems",
                column: "SourceClaimDocumentId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "EvaluationLineItems");

            migrationBuilder.DropTable(
                name: "ClaimEvaluations");
        }
    }
}
