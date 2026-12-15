using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ClaimSphere.Api.Migrations
{
    /// <inheritdoc />
    public partial class AddSettlementAndRequestWithdrawal : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "WithdrawalReason",
                table: "InformationRequests",
                type: "nvarchar(max)",
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "WithdrawnAt",
                table: "InformationRequests",
                type: "datetime2",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "WithdrawnByEmployeeId",
                table: "InformationRequests",
                type: "int",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "ClaimSettlements",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    ClaimId = table.Column<int>(type: "int", nullable: false),
                    ApprovedAmount = table.Column<decimal>(type: "decimal(18,2)", nullable: false),
                    DecisionType = table.Column<int>(type: "int", nullable: true),
                    BasisEvaluationIds = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    Status = table.Column<int>(type: "int", nullable: false),
                    SettlementAmount = table.Column<decimal>(type: "decimal(18,2)", nullable: true),
                    Method = table.Column<int>(type: "int", nullable: true),
                    Reference = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    InternalNote = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    StartedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                    StartedByEmployeeId = table.Column<int>(type: "int", nullable: false),
                    RecordedAt = table.Column<DateTime>(type: "datetime2", nullable: true),
                    RecordedByEmployeeId = table.Column<int>(type: "int", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ClaimSettlements", x => x.Id);
                    table.ForeignKey(
                        name: "FK_ClaimSettlements_Claims_ClaimId",
                        column: x => x.ClaimId,
                        principalTable: "Claims",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_ClaimSettlements_Employees_RecordedByEmployeeId",
                        column: x => x.RecordedByEmployeeId,
                        principalTable: "Employees",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_ClaimSettlements_Employees_StartedByEmployeeId",
                        column: x => x.StartedByEmployeeId,
                        principalTable: "Employees",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_InformationRequests_WithdrawnByEmployeeId",
                table: "InformationRequests",
                column: "WithdrawnByEmployeeId");

            migrationBuilder.CreateIndex(
                name: "IX_ClaimSettlements_ClaimId",
                table: "ClaimSettlements",
                column: "ClaimId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_ClaimSettlements_RecordedByEmployeeId",
                table: "ClaimSettlements",
                column: "RecordedByEmployeeId");

            migrationBuilder.CreateIndex(
                name: "IX_ClaimSettlements_StartedByEmployeeId",
                table: "ClaimSettlements",
                column: "StartedByEmployeeId");

            migrationBuilder.AddForeignKey(
                name: "FK_InformationRequests_Employees_WithdrawnByEmployeeId",
                table: "InformationRequests",
                column: "WithdrawnByEmployeeId",
                principalTable: "Employees",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_InformationRequests_Employees_WithdrawnByEmployeeId",
                table: "InformationRequests");

            migrationBuilder.DropTable(
                name: "ClaimSettlements");

            migrationBuilder.DropIndex(
                name: "IX_InformationRequests_WithdrawnByEmployeeId",
                table: "InformationRequests");

            migrationBuilder.DropColumn(
                name: "WithdrawalReason",
                table: "InformationRequests");

            migrationBuilder.DropColumn(
                name: "WithdrawnAt",
                table: "InformationRequests");

            migrationBuilder.DropColumn(
                name: "WithdrawnByEmployeeId",
                table: "InformationRequests");
        }
    }
}
