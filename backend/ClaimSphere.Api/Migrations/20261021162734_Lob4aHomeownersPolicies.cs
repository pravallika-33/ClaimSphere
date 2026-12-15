using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

#pragma warning disable CA1814 // Prefer jagged arrays over multidimensional

namespace ClaimSphere.Api.Migrations
{
    /// <summary>
    /// LOB Phase 4a: Homeowners policies. The insured home (InsuredProperties, one per policy), three
    /// homeowners details on coverage rows (extended replacement %, settlement basis, months), and the six
    /// Homeowners coverage definitions, which make the product issuable. Additive only.
    /// </summary>
    public partial class Lob4aHomeownersPolicies : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "ExtendedReplacementPercent",
                table: "PolicyCoverages",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "LimitMonths",
                table: "PolicyCoverages",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "SettlementBasis",
                table: "PolicyCoverages",
                type: "int",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "InsuredProperties",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    PolicyId = table.Column<int>(type: "int", nullable: false),
                    Street = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                    City = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                    State = table.Column<string>(type: "nvarchar(2)", maxLength: 2, nullable: false),
                    Zip = table.Column<string>(type: "nvarchar(5)", maxLength: 5, nullable: false),
                    YearBuilt = table.Column<int>(type: "int", nullable: false),
                    ConstructionType = table.Column<int>(type: "int", nullable: false),
                    SquareFeet = table.Column<int>(type: "int", nullable: true),
                    ReplacementCost = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: false),
                    RoofYear = table.Column<int>(type: "int", nullable: false),
                    RoofMaterial = table.Column<int>(type: "int", nullable: false),
                    Occupancy = table.Column<int>(type: "int", nullable: false),
                    MortgageCompany = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: true),
                    MortgageLoanNumber = table.Column<string>(type: "nvarchar(60)", maxLength: 60, nullable: true),
                    CreatedAt = table.Column<DateTime>(type: "datetime2", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_InsuredProperties", x => x.Id);
                    table.ForeignKey(
                        name: "FK_InsuredProperties_Policies_PolicyId",
                        column: x => x.PolicyId,
                        principalTable: "Policies",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.InsertData(
                table: "CoverageDefinitions",
                columns: new[] { "CoverageType", "ProductLine", "DisplayName", "EffectiveDate", "IsActive" },
                values: new object[,]
                {
                    { 5, 1, "Dwelling", new DateOnly(2000, 1, 1), true },
                    { 6, 1, "Other Structures", new DateOnly(2000, 1, 1), true },
                    { 7, 1, "Personal Property", new DateOnly(2000, 1, 1), true },
                    { 8, 1, "Loss of Use", new DateOnly(2000, 1, 1), true },
                    { 9, 1, "Personal Liability", new DateOnly(2000, 1, 1), true },
                    { 10, 1, "Medical Payments", new DateOnly(2000, 1, 1), true }
                });

            migrationBuilder.CreateIndex(
                name: "IX_InsuredProperties_PolicyId",
                table: "InsuredProperties",
                column: "PolicyId",
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "InsuredProperties");

            migrationBuilder.DeleteData(
                table: "CoverageDefinitions",
                keyColumns: new[] { "CoverageType", "ProductLine" },
                keyValues: new object[] { 5, 1 });

            migrationBuilder.DeleteData(
                table: "CoverageDefinitions",
                keyColumns: new[] { "CoverageType", "ProductLine" },
                keyValues: new object[] { 6, 1 });

            migrationBuilder.DeleteData(
                table: "CoverageDefinitions",
                keyColumns: new[] { "CoverageType", "ProductLine" },
                keyValues: new object[] { 7, 1 });

            migrationBuilder.DeleteData(
                table: "CoverageDefinitions",
                keyColumns: new[] { "CoverageType", "ProductLine" },
                keyValues: new object[] { 8, 1 });

            migrationBuilder.DeleteData(
                table: "CoverageDefinitions",
                keyColumns: new[] { "CoverageType", "ProductLine" },
                keyValues: new object[] { 9, 1 });

            migrationBuilder.DeleteData(
                table: "CoverageDefinitions",
                keyColumns: new[] { "CoverageType", "ProductLine" },
                keyValues: new object[] { 10, 1 });

            migrationBuilder.DropColumn(
                name: "ExtendedReplacementPercent",
                table: "PolicyCoverages");

            migrationBuilder.DropColumn(
                name: "LimitMonths",
                table: "PolicyCoverages");

            migrationBuilder.DropColumn(
                name: "SettlementBasis",
                table: "PolicyCoverages");
        }
    }
}
