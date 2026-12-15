using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

#pragma warning disable CA1814 // Prefer jagged arrays over multidimensional

namespace ClaimSphere.Api.Migrations
{
    /// <inheritdoc />
    public partial class Stage5LightLob : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_PolicyCoverages_PolicyId_CoverageType",
                table: "PolicyCoverages");

            migrationBuilder.AddColumn<DateOnly>(
                name: "RetroactiveDate",
                table: "PolicyTerms",
                type: "date",
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "WrittenPremium",
                table: "PolicyTerms",
                type: "decimal(18,2)",
                precision: 18,
                scale: 2,
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "AggregateLimit",
                table: "PolicyCoverages",
                type: "decimal(18,2)",
                precision: 18,
                scale: 2,
                nullable: true);

            migrationBuilder.CreateTable(
                name: "InsuredBusinesses",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    PolicyId = table.Column<int>(type: "int", nullable: false),
                    LegalName = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                    Industry = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                    Employees = table.Column<int>(type: "int", nullable: false),
                    AnnualRevenue = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: false),
                    AnnualPayroll = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: true),
                    State = table.Column<string>(type: "nvarchar(2)", maxLength: 2, nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "datetime2", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_InsuredBusinesses", x => x.Id);
                    table.ForeignKey(
                        name: "FK_InsuredBusinesses_Policies_PolicyId",
                        column: x => x.PolicyId,
                        principalTable: "Policies",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "LiabilityClaimDetails",
                columns: table => new
                {
                    ClaimId = table.Column<int>(type: "int", nullable: false),
                    Allegation = table.Column<int>(type: "int", nullable: false),
                    LawsuitFiled = table.Column<bool>(type: "bit", nullable: false),
                    LawsuitFiledOn = table.Column<DateOnly>(type: "date", nullable: true),
                    DefenseCounsel = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_LiabilityClaimDetails", x => x.ClaimId);
                    table.ForeignKey(
                        name: "FK_LiabilityClaimDetails_Claims_ClaimId",
                        column: x => x.ClaimId,
                        principalTable: "Claims",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "WorkersCompClaimDetails",
                columns: table => new
                {
                    ClaimId = table.Column<int>(type: "int", nullable: false),
                    InjuredEmployeeName = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                    JobTitle = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true),
                    Injury = table.Column<int>(type: "int", nullable: false),
                    BodyPart = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true),
                    LostTime = table.Column<bool>(type: "bit", nullable: false),
                    LostTimeDays = table.Column<int>(type: "int", nullable: true),
                    BackToWorkOn = table.Column<DateOnly>(type: "date", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_WorkersCompClaimDetails", x => x.ClaimId);
                    table.ForeignKey(
                        name: "FK_WorkersCompClaimDetails_Claims_ClaimId",
                        column: x => x.ClaimId,
                        principalTable: "Claims",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.InsertData(
                table: "CoverageDefinitions",
                columns: new[] { "CoverageType", "ProductLine", "DisplayName", "EffectiveDate", "IsActive" },
                values: new object[,]
                {
                    { 0, 2, "Collision", new DateOnly(2000, 1, 1), true },
                    { 1, 2, "Comprehensive", new DateOnly(2000, 1, 1), true },
                    { 2, 2, "Property Damage Liability", new DateOnly(2000, 1, 1), true },
                    { 3, 2, "Bodily Injury Liability", new DateOnly(2000, 1, 1), true },
                    { 5, 3, "Dwelling", new DateOnly(2000, 1, 1), true },
                    { 5, 5, "Dwelling (walls-in)", new DateOnly(2000, 1, 1), true },
                    { 6, 3, "Other Structures", new DateOnly(2000, 1, 1), true },
                    { 7, 4, "Personal Property", new DateOnly(2000, 1, 1), true },
                    { 7, 5, "Personal Property", new DateOnly(2000, 1, 1), true },
                    { 8, 4, "Loss of Use", new DateOnly(2000, 1, 1), true },
                    { 8, 5, "Loss of Use", new DateOnly(2000, 1, 1), true },
                    { 9, 3, "Personal Liability", new DateOnly(2000, 1, 1), true },
                    { 9, 4, "Personal Liability", new DateOnly(2000, 1, 1), true },
                    { 9, 5, "Personal Liability", new DateOnly(2000, 1, 1), true },
                    { 10, 4, "Medical Payments", new DateOnly(2000, 1, 1), true },
                    { 10, 5, "Medical Payments", new DateOnly(2000, 1, 1), true },
                    { 11, 2, "Hired & Non-owned Auto", new DateOnly(2000, 1, 1), true },
                    { 12, 3, "Fair Rental Value", new DateOnly(2000, 1, 1), true },
                    { 13, 5, "Loss Assessment", new DateOnly(2000, 1, 1), true },
                    { 14, 6, "Bodily Injury & Property Damage", new DateOnly(2000, 1, 1), true },
                    { 15, 6, "Personal & Advertising Injury", new DateOnly(2000, 1, 1), true },
                    { 16, 6, "Premises Medical Payments", new DateOnly(2000, 1, 1), true },
                    { 17, 6, "Damage to Rented Premises", new DateOnly(2000, 1, 1), true },
                    { 18, 7, "Professional Liability", new DateOnly(2000, 1, 1), true },
                    { 19, 8, "Breach Response", new DateOnly(2000, 1, 1), true },
                    { 20, 8, "Cyber Business Interruption", new DateOnly(2000, 1, 1), true },
                    { 21, 8, "Network Security & Privacy Liability", new DateOnly(2000, 1, 1), true },
                    { 22, 9, "Employment Practices Liability", new DateOnly(2000, 1, 1), true },
                    { 23, 10, "D&O Side A", new DateOnly(2000, 1, 1), true },
                    { 24, 10, "D&O Side B", new DateOnly(2000, 1, 1), true },
                    { 25, 10, "D&O Side C", new DateOnly(2000, 1, 1), true },
                    { 26, 11, "Medical Professional Liability", new DateOnly(2000, 1, 1), true },
                    { 27, 12, "Workers' Compensation", new DateOnly(2000, 1, 1), true },
                    { 28, 12, "Employer's Liability", new DateOnly(2000, 1, 1), true }
                });

            migrationBuilder.CreateIndex(
                name: "IX_PolicyCoverages_PolicyId_CoverageType",
                table: "PolicyCoverages",
                columns: new[] { "PolicyId", "CoverageType" });

            migrationBuilder.CreateIndex(
                name: "IX_InsuredBusinesses_PolicyId",
                table: "InsuredBusinesses",
                column: "PolicyId",
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "InsuredBusinesses");

            migrationBuilder.DropTable(
                name: "LiabilityClaimDetails");

            migrationBuilder.DropTable(
                name: "WorkersCompClaimDetails");

            migrationBuilder.DropIndex(
                name: "IX_PolicyCoverages_PolicyId_CoverageType",
                table: "PolicyCoverages");

            migrationBuilder.DeleteData(
                table: "CoverageDefinitions",
                keyColumns: new[] { "CoverageType", "ProductLine" },
                keyValues: new object[] { 0, 2 });

            migrationBuilder.DeleteData(
                table: "CoverageDefinitions",
                keyColumns: new[] { "CoverageType", "ProductLine" },
                keyValues: new object[] { 1, 2 });

            migrationBuilder.DeleteData(
                table: "CoverageDefinitions",
                keyColumns: new[] { "CoverageType", "ProductLine" },
                keyValues: new object[] { 2, 2 });

            migrationBuilder.DeleteData(
                table: "CoverageDefinitions",
                keyColumns: new[] { "CoverageType", "ProductLine" },
                keyValues: new object[] { 3, 2 });

            migrationBuilder.DeleteData(
                table: "CoverageDefinitions",
                keyColumns: new[] { "CoverageType", "ProductLine" },
                keyValues: new object[] { 5, 3 });

            migrationBuilder.DeleteData(
                table: "CoverageDefinitions",
                keyColumns: new[] { "CoverageType", "ProductLine" },
                keyValues: new object[] { 5, 5 });

            migrationBuilder.DeleteData(
                table: "CoverageDefinitions",
                keyColumns: new[] { "CoverageType", "ProductLine" },
                keyValues: new object[] { 6, 3 });

            migrationBuilder.DeleteData(
                table: "CoverageDefinitions",
                keyColumns: new[] { "CoverageType", "ProductLine" },
                keyValues: new object[] { 7, 4 });

            migrationBuilder.DeleteData(
                table: "CoverageDefinitions",
                keyColumns: new[] { "CoverageType", "ProductLine" },
                keyValues: new object[] { 7, 5 });

            migrationBuilder.DeleteData(
                table: "CoverageDefinitions",
                keyColumns: new[] { "CoverageType", "ProductLine" },
                keyValues: new object[] { 8, 4 });

            migrationBuilder.DeleteData(
                table: "CoverageDefinitions",
                keyColumns: new[] { "CoverageType", "ProductLine" },
                keyValues: new object[] { 8, 5 });

            migrationBuilder.DeleteData(
                table: "CoverageDefinitions",
                keyColumns: new[] { "CoverageType", "ProductLine" },
                keyValues: new object[] { 9, 3 });

            migrationBuilder.DeleteData(
                table: "CoverageDefinitions",
                keyColumns: new[] { "CoverageType", "ProductLine" },
                keyValues: new object[] { 9, 4 });

            migrationBuilder.DeleteData(
                table: "CoverageDefinitions",
                keyColumns: new[] { "CoverageType", "ProductLine" },
                keyValues: new object[] { 9, 5 });

            migrationBuilder.DeleteData(
                table: "CoverageDefinitions",
                keyColumns: new[] { "CoverageType", "ProductLine" },
                keyValues: new object[] { 10, 4 });

            migrationBuilder.DeleteData(
                table: "CoverageDefinitions",
                keyColumns: new[] { "CoverageType", "ProductLine" },
                keyValues: new object[] { 10, 5 });

            migrationBuilder.DeleteData(
                table: "CoverageDefinitions",
                keyColumns: new[] { "CoverageType", "ProductLine" },
                keyValues: new object[] { 11, 2 });

            migrationBuilder.DeleteData(
                table: "CoverageDefinitions",
                keyColumns: new[] { "CoverageType", "ProductLine" },
                keyValues: new object[] { 12, 3 });

            migrationBuilder.DeleteData(
                table: "CoverageDefinitions",
                keyColumns: new[] { "CoverageType", "ProductLine" },
                keyValues: new object[] { 13, 5 });

            migrationBuilder.DeleteData(
                table: "CoverageDefinitions",
                keyColumns: new[] { "CoverageType", "ProductLine" },
                keyValues: new object[] { 14, 6 });

            migrationBuilder.DeleteData(
                table: "CoverageDefinitions",
                keyColumns: new[] { "CoverageType", "ProductLine" },
                keyValues: new object[] { 15, 6 });

            migrationBuilder.DeleteData(
                table: "CoverageDefinitions",
                keyColumns: new[] { "CoverageType", "ProductLine" },
                keyValues: new object[] { 16, 6 });

            migrationBuilder.DeleteData(
                table: "CoverageDefinitions",
                keyColumns: new[] { "CoverageType", "ProductLine" },
                keyValues: new object[] { 17, 6 });

            migrationBuilder.DeleteData(
                table: "CoverageDefinitions",
                keyColumns: new[] { "CoverageType", "ProductLine" },
                keyValues: new object[] { 18, 7 });

            migrationBuilder.DeleteData(
                table: "CoverageDefinitions",
                keyColumns: new[] { "CoverageType", "ProductLine" },
                keyValues: new object[] { 19, 8 });

            migrationBuilder.DeleteData(
                table: "CoverageDefinitions",
                keyColumns: new[] { "CoverageType", "ProductLine" },
                keyValues: new object[] { 20, 8 });

            migrationBuilder.DeleteData(
                table: "CoverageDefinitions",
                keyColumns: new[] { "CoverageType", "ProductLine" },
                keyValues: new object[] { 21, 8 });

            migrationBuilder.DeleteData(
                table: "CoverageDefinitions",
                keyColumns: new[] { "CoverageType", "ProductLine" },
                keyValues: new object[] { 22, 9 });

            migrationBuilder.DeleteData(
                table: "CoverageDefinitions",
                keyColumns: new[] { "CoverageType", "ProductLine" },
                keyValues: new object[] { 23, 10 });

            migrationBuilder.DeleteData(
                table: "CoverageDefinitions",
                keyColumns: new[] { "CoverageType", "ProductLine" },
                keyValues: new object[] { 24, 10 });

            migrationBuilder.DeleteData(
                table: "CoverageDefinitions",
                keyColumns: new[] { "CoverageType", "ProductLine" },
                keyValues: new object[] { 25, 10 });

            migrationBuilder.DeleteData(
                table: "CoverageDefinitions",
                keyColumns: new[] { "CoverageType", "ProductLine" },
                keyValues: new object[] { 26, 11 });

            migrationBuilder.DeleteData(
                table: "CoverageDefinitions",
                keyColumns: new[] { "CoverageType", "ProductLine" },
                keyValues: new object[] { 27, 12 });

            migrationBuilder.DeleteData(
                table: "CoverageDefinitions",
                keyColumns: new[] { "CoverageType", "ProductLine" },
                keyValues: new object[] { 28, 12 });

            migrationBuilder.DropColumn(
                name: "RetroactiveDate",
                table: "PolicyTerms");

            migrationBuilder.DropColumn(
                name: "WrittenPremium",
                table: "PolicyTerms");

            migrationBuilder.DropColumn(
                name: "AggregateLimit",
                table: "PolicyCoverages");

            migrationBuilder.CreateIndex(
                name: "IX_PolicyCoverages_PolicyId_CoverageType",
                table: "PolicyCoverages",
                columns: new[] { "PolicyId", "CoverageType" },
                unique: true);
        }
    }
}
