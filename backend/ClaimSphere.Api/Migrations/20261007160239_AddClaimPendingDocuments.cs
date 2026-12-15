using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ClaimSphere.Api.Migrations
{
    /// <inheritdoc />
    public partial class AddClaimPendingDocuments : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AlterColumn<decimal>(
                name: "EstimatedLossAmount",
                table: "Claims",
                type: "decimal(18,2)",
                nullable: true,
                oldClrType: typeof(decimal),
                oldType: "decimal(18,2)");

            migrationBuilder.AddColumn<string>(
                name: "DamagedArea",
                table: "Claims",
                type: "nvarchar(max)",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "IntakeJson",
                table: "Claims",
                type: "nvarchar(max)",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "ClaimPendingDocuments",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    ClaimId = table.Column<int>(type: "int", nullable: false),
                    DocumentType = table.Column<int>(type: "int", nullable: false),
                    PromisedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                    DueAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                    ReceivedAt = table.Column<DateTime>(type: "datetime2", nullable: true),
                    ReceivedDocumentId = table.Column<int>(type: "int", nullable: true),
                    WaivedAt = table.Column<DateTime>(type: "datetime2", nullable: true),
                    WaivedReason = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    WaivedByEmployeeId = table.Column<int>(type: "int", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ClaimPendingDocuments", x => x.Id);
                    table.ForeignKey(
                        name: "FK_ClaimPendingDocuments_ClaimDocuments_ReceivedDocumentId",
                        column: x => x.ReceivedDocumentId,
                        principalTable: "ClaimDocuments",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_ClaimPendingDocuments_Claims_ClaimId",
                        column: x => x.ClaimId,
                        principalTable: "Claims",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_ClaimPendingDocuments_Employees_WaivedByEmployeeId",
                        column: x => x.WaivedByEmployeeId,
                        principalTable: "Employees",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_ClaimPendingDocuments_ClaimId",
                table: "ClaimPendingDocuments",
                column: "ClaimId");

            migrationBuilder.CreateIndex(
                name: "IX_ClaimPendingDocuments_ReceivedDocumentId",
                table: "ClaimPendingDocuments",
                column: "ReceivedDocumentId");

            migrationBuilder.CreateIndex(
                name: "IX_ClaimPendingDocuments_WaivedByEmployeeId",
                table: "ClaimPendingDocuments",
                column: "WaivedByEmployeeId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "ClaimPendingDocuments");

            migrationBuilder.DropColumn(
                name: "DamagedArea",
                table: "Claims");

            migrationBuilder.DropColumn(
                name: "IntakeJson",
                table: "Claims");

            migrationBuilder.AlterColumn<decimal>(
                name: "EstimatedLossAmount",
                table: "Claims",
                type: "decimal(18,2)",
                nullable: false,
                defaultValue: 0m,
                oldClrType: typeof(decimal),
                oldType: "decimal(18,2)",
                oldNullable: true);
        }
    }
}
