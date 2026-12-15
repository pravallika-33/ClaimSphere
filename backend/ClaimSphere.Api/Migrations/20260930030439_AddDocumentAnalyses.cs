using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ClaimSphere.Api.Migrations
{
    /// <inheritdoc />
    public partial class AddDocumentAnalyses : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "DocumentAnalyses",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    ClaimDocumentId = table.Column<int>(type: "int", nullable: false),
                    ClaimId = table.Column<int>(type: "int", nullable: false),
                    AnalysisType = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    Status = table.Column<int>(type: "int", nullable: false),
                    ExtractedJson = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    ComparisonJson = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    Provider = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    Model = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    PromptVersion = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    FileHash = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    RequestedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                    RequestedByEmployeeId = table.Column<int>(type: "int", nullable: true),
                    CompletedAt = table.Column<DateTime>(type: "datetime2", nullable: true),
                    ReviewOutcome = table.Column<int>(type: "int", nullable: true),
                    ReviewNote = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    ReviewedAt = table.Column<DateTime>(type: "datetime2", nullable: true),
                    ReviewedByEmployeeId = table.Column<int>(type: "int", nullable: true),
                    AppliedToEvaluationAt = table.Column<DateTime>(type: "datetime2", nullable: true),
                    ErrorMessage = table.Column<string>(type: "nvarchar(max)", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_DocumentAnalyses", x => x.Id);
                    table.ForeignKey(
                        name: "FK_DocumentAnalyses_ClaimDocuments_ClaimDocumentId",
                        column: x => x.ClaimDocumentId,
                        principalTable: "ClaimDocuments",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_DocumentAnalyses_Claims_ClaimId",
                        column: x => x.ClaimId,
                        principalTable: "Claims",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_DocumentAnalyses_Employees_RequestedByEmployeeId",
                        column: x => x.RequestedByEmployeeId,
                        principalTable: "Employees",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_DocumentAnalyses_Employees_ReviewedByEmployeeId",
                        column: x => x.ReviewedByEmployeeId,
                        principalTable: "Employees",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_EvaluationLineItems_SourceDocumentAnalysisId",
                table: "EvaluationLineItems",
                column: "SourceDocumentAnalysisId");

            migrationBuilder.CreateIndex(
                name: "IX_DocumentAnalyses_ClaimDocumentId",
                table: "DocumentAnalyses",
                column: "ClaimDocumentId");

            migrationBuilder.CreateIndex(
                name: "IX_DocumentAnalyses_ClaimId",
                table: "DocumentAnalyses",
                column: "ClaimId");

            migrationBuilder.CreateIndex(
                name: "IX_DocumentAnalyses_RequestedByEmployeeId",
                table: "DocumentAnalyses",
                column: "RequestedByEmployeeId");

            migrationBuilder.CreateIndex(
                name: "IX_DocumentAnalyses_ReviewedByEmployeeId",
                table: "DocumentAnalyses",
                column: "ReviewedByEmployeeId");

            migrationBuilder.AddForeignKey(
                name: "FK_EvaluationLineItems_DocumentAnalyses_SourceDocumentAnalysisId",
                table: "EvaluationLineItems",
                column: "SourceDocumentAnalysisId",
                principalTable: "DocumentAnalyses",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_EvaluationLineItems_DocumentAnalyses_SourceDocumentAnalysisId",
                table: "EvaluationLineItems");

            migrationBuilder.DropTable(
                name: "DocumentAnalyses");

            migrationBuilder.DropIndex(
                name: "IX_EvaluationLineItems_SourceDocumentAnalysisId",
                table: "EvaluationLineItems");
        }
    }
}
