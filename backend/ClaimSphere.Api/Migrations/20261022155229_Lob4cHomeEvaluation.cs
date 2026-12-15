using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

#pragma warning disable CA1814 // Prefer jagged arrays over multidimensional

namespace ClaimSphere.Api.Migrations
{
    /// <inheritdoc />
    public partial class Lob4cHomeEvaluation : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<decimal>(
                name: "ActualCashValue",
                table: "EvaluationLineItems",
                type: "decimal(18,2)",
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "AgeYears",
                table: "EvaluationLineItems",
                type: "decimal(18,2)",
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "Depreciation",
                table: "EvaluationLineItems",
                type: "decimal(18,2)",
                nullable: true);

            migrationBuilder.AddColumn<DateOnly>(
                name: "ExpenseDate",
                table: "EvaluationLineItems",
                type: "date",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "ItemLifespanId",
                table: "EvaluationLineItems",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "LifespanYears",
                table: "EvaluationLineItems",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "WearOverrideReason",
                table: "EvaluationLineItems",
                type: "nvarchar(500)",
                maxLength: 500,
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "WearPercent",
                table: "EvaluationLineItems",
                type: "decimal(18,2)",
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "HeldBackAmount",
                table: "ClaimSettlements",
                type: "decimal(18,2)",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "HeldBackReleaseReason",
                table: "ClaimSettlements",
                type: "nvarchar(500)",
                maxLength: 500,
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "HeldBackReleasedAt",
                table: "ClaimSettlements",
                type: "datetime2",
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "InvoiceTotal",
                table: "ClaimSettlements",
                type: "decimal(18,2)",
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "ReceiptsTotal",
                table: "ClaimSettlements",
                type: "decimal(18,2)",
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "SecondPaidAt",
                table: "ClaimSettlements",
                type: "datetime2",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "SecondPaidByEmployeeId",
                table: "ClaimSettlements",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "SecondPaymentAmount",
                table: "ClaimSettlements",
                type: "decimal(18,2)",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "SecondPaymentMethod",
                table: "ClaimSettlements",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "SecondPaymentNote",
                table: "ClaimSettlements",
                type: "nvarchar(1000)",
                maxLength: 1000,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "SecondPaymentReference",
                table: "ClaimSettlements",
                type: "nvarchar(100)",
                maxLength: 100,
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "HeldBackAmount",
                table: "Claims",
                type: "decimal(18,2)",
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "ActualCashValueTotal",
                table: "ClaimEvaluations",
                type: "decimal(18,2)",
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "DeductibleApplied",
                table: "ClaimEvaluations",
                type: "decimal(18,2)",
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "DepreciationTotal",
                table: "ClaimEvaluations",
                type: "decimal(18,2)",
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "HeldBackAmount",
                table: "ClaimEvaluations",
                type: "decimal(18,2)",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "ItemLifespans",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    Name = table.Column<string>(type: "nvarchar(80)", maxLength: 80, nullable: false),
                    ForCoverage = table.Column<int>(type: "int", nullable: false),
                    LifespanYears = table.Column<int>(type: "int", nullable: true),
                    SortOrder = table.Column<int>(type: "int", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ItemLifespans", x => x.Id);
                });

            migrationBuilder.InsertData(
                table: "ItemLifespans",
                columns: new[] { "Id", "ForCoverage", "LifespanYears", "Name", "SortOrder" },
                values: new object[,]
                {
                    { 1, 5, 20, "Cabinets", 1 },
                    { 2, 5, 20, "Countertops", 2 },
                    { 3, 5, 12, "Fixtures and built-in appliances", 3 },
                    { 4, 5, 70, "Walls and ceilings", 4 },
                    { 5, 5, 10, "Paint and wallpaper", 5 },
                    { 6, 5, 10, "Carpet", 6 },
                    { 7, 5, 40, "Hard flooring (wood, tile)", 7 },
                    { 8, 5, 20, "Roof", 8 },
                    { 9, 5, 30, "Doors and windows", 9 },
                    { 10, 5, 40, "Electrical and plumbing", 10 },
                    { 11, 5, null, "Cleaning, labor and debris removal", 11 },
                    { 12, 7, 12, "Furniture", 12 },
                    { 13, 7, 6, "Electronics", 13 },
                    { 14, 7, 12, "Large appliances", 14 },
                    { 15, 7, 10, "Small appliances", 15 },
                    { 16, 7, 5, "Clothing and textiles", 16 },
                    { 17, 7, 15, "Kitchenware and dishes", 17 },
                    { 18, 7, null, "Food and supplies", 18 }
                });

            migrationBuilder.CreateIndex(
                name: "IX_EvaluationLineItems_ItemLifespanId",
                table: "EvaluationLineItems",
                column: "ItemLifespanId");

            migrationBuilder.AddForeignKey(
                name: "FK_EvaluationLineItems_ItemLifespans_ItemLifespanId",
                table: "EvaluationLineItems",
                column: "ItemLifespanId",
                principalTable: "ItemLifespans",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_EvaluationLineItems_ItemLifespans_ItemLifespanId",
                table: "EvaluationLineItems");

            migrationBuilder.DropTable(
                name: "ItemLifespans");

            migrationBuilder.DropIndex(
                name: "IX_EvaluationLineItems_ItemLifespanId",
                table: "EvaluationLineItems");

            migrationBuilder.DropColumn(
                name: "ActualCashValue",
                table: "EvaluationLineItems");

            migrationBuilder.DropColumn(
                name: "AgeYears",
                table: "EvaluationLineItems");

            migrationBuilder.DropColumn(
                name: "Depreciation",
                table: "EvaluationLineItems");

            migrationBuilder.DropColumn(
                name: "ExpenseDate",
                table: "EvaluationLineItems");

            migrationBuilder.DropColumn(
                name: "ItemLifespanId",
                table: "EvaluationLineItems");

            migrationBuilder.DropColumn(
                name: "LifespanYears",
                table: "EvaluationLineItems");

            migrationBuilder.DropColumn(
                name: "WearOverrideReason",
                table: "EvaluationLineItems");

            migrationBuilder.DropColumn(
                name: "WearPercent",
                table: "EvaluationLineItems");

            migrationBuilder.DropColumn(
                name: "HeldBackAmount",
                table: "ClaimSettlements");

            migrationBuilder.DropColumn(
                name: "HeldBackReleaseReason",
                table: "ClaimSettlements");

            migrationBuilder.DropColumn(
                name: "HeldBackReleasedAt",
                table: "ClaimSettlements");

            migrationBuilder.DropColumn(
                name: "InvoiceTotal",
                table: "ClaimSettlements");

            migrationBuilder.DropColumn(
                name: "ReceiptsTotal",
                table: "ClaimSettlements");

            migrationBuilder.DropColumn(
                name: "SecondPaidAt",
                table: "ClaimSettlements");

            migrationBuilder.DropColumn(
                name: "SecondPaidByEmployeeId",
                table: "ClaimSettlements");

            migrationBuilder.DropColumn(
                name: "SecondPaymentAmount",
                table: "ClaimSettlements");

            migrationBuilder.DropColumn(
                name: "SecondPaymentMethod",
                table: "ClaimSettlements");

            migrationBuilder.DropColumn(
                name: "SecondPaymentNote",
                table: "ClaimSettlements");

            migrationBuilder.DropColumn(
                name: "SecondPaymentReference",
                table: "ClaimSettlements");

            migrationBuilder.DropColumn(
                name: "HeldBackAmount",
                table: "Claims");

            migrationBuilder.DropColumn(
                name: "ActualCashValueTotal",
                table: "ClaimEvaluations");

            migrationBuilder.DropColumn(
                name: "DeductibleApplied",
                table: "ClaimEvaluations");

            migrationBuilder.DropColumn(
                name: "DepreciationTotal",
                table: "ClaimEvaluations");

            migrationBuilder.DropColumn(
                name: "HeldBackAmount",
                table: "ClaimEvaluations");
        }
    }
}
