using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

#pragma warning disable CA1814 // Prefer jagged arrays over multidimensional

namespace ClaimSphere.Api.Migrations
{
    /// <summary>
    /// LOB Phase 0: every policy records its product (all existing policies are Personal Auto, the
    /// default 0), the CoverageDefinitions table says which coverages each product offers (Personal
    /// Auto's five; other products get theirs in their own LOB phase), and the 11 new products get their
    /// own policy number counters (CA, DF, RT, CO, GL, PL, CY, EP, DO, MM, WC). Additive only.
    /// </summary>
    public partial class Lob0ProductLineAndCoverageDefinitions : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "ProductLine",
                table: "Policies",
                type: "int",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.CreateTable(
                name: "CoverageDefinitions",
                columns: table => new
                {
                    CoverageType = table.Column<int>(type: "int", nullable: false),
                    ProductLine = table.Column<int>(type: "int", nullable: false),
                    DisplayName = table.Column<string>(type: "nvarchar(60)", maxLength: 60, nullable: false),
                    IsActive = table.Column<bool>(type: "bit", nullable: false),
                    EffectiveDate = table.Column<DateOnly>(type: "date", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CoverageDefinitions", x => new { x.CoverageType, x.ProductLine });
                });

            migrationBuilder.InsertData(
                table: "CoverageDefinitions",
                columns: new[] { "CoverageType", "ProductLine", "DisplayName", "EffectiveDate", "IsActive" },
                values: new object[,]
                {
                    { 0, 0, "Collision", new DateOnly(2000, 1, 1), true },
                    { 1, 0, "Comprehensive", new DateOnly(2000, 1, 1), true },
                    { 2, 0, "Property Damage Liability", new DateOnly(2000, 1, 1), true },
                    { 3, 0, "Bodily Injury Liability", new DateOnly(2000, 1, 1), true },
                    { 4, 0, "Roadside & Mobility", new DateOnly(2000, 1, 1), true }
                });

            migrationBuilder.CreateIndex(
                name: "IX_Policies_ProductLine",
                table: "Policies",
                column: "ProductLine");

            // Policy number counters for the new products, like AutoPolicyNumbers / HomePolicyNumbers.
            migrationBuilder.Sql("CREATE SEQUENCE [dbo].[CommercialAutoPolicyNumbers] AS int START WITH 1 INCREMENT BY 1 NO CACHE;");
            migrationBuilder.Sql("CREATE SEQUENCE [dbo].[DwellingFirePolicyNumbers] AS int START WITH 1 INCREMENT BY 1 NO CACHE;");
            migrationBuilder.Sql("CREATE SEQUENCE [dbo].[RentersPolicyNumbers] AS int START WITH 1 INCREMENT BY 1 NO CACHE;");
            migrationBuilder.Sql("CREATE SEQUENCE [dbo].[CondoPolicyNumbers] AS int START WITH 1 INCREMENT BY 1 NO CACHE;");
            migrationBuilder.Sql("CREATE SEQUENCE [dbo].[GeneralLiabilityPolicyNumbers] AS int START WITH 1 INCREMENT BY 1 NO CACHE;");
            migrationBuilder.Sql("CREATE SEQUENCE [dbo].[ProfessionalLiabilityPolicyNumbers] AS int START WITH 1 INCREMENT BY 1 NO CACHE;");
            migrationBuilder.Sql("CREATE SEQUENCE [dbo].[CyberPolicyNumbers] AS int START WITH 1 INCREMENT BY 1 NO CACHE;");
            migrationBuilder.Sql("CREATE SEQUENCE [dbo].[EmploymentPracticesPolicyNumbers] AS int START WITH 1 INCREMENT BY 1 NO CACHE;");
            migrationBuilder.Sql("CREATE SEQUENCE [dbo].[DirectorsAndOfficersPolicyNumbers] AS int START WITH 1 INCREMENT BY 1 NO CACHE;");
            migrationBuilder.Sql("CREATE SEQUENCE [dbo].[MedicalMalpracticePolicyNumbers] AS int START WITH 1 INCREMENT BY 1 NO CACHE;");
            migrationBuilder.Sql("CREATE SEQUENCE [dbo].[WorkersCompPolicyNumbers] AS int START WITH 1 INCREMENT BY 1 NO CACHE;");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("DROP SEQUENCE [dbo].[CommercialAutoPolicyNumbers];");
            migrationBuilder.Sql("DROP SEQUENCE [dbo].[DwellingFirePolicyNumbers];");
            migrationBuilder.Sql("DROP SEQUENCE [dbo].[RentersPolicyNumbers];");
            migrationBuilder.Sql("DROP SEQUENCE [dbo].[CondoPolicyNumbers];");
            migrationBuilder.Sql("DROP SEQUENCE [dbo].[GeneralLiabilityPolicyNumbers];");
            migrationBuilder.Sql("DROP SEQUENCE [dbo].[ProfessionalLiabilityPolicyNumbers];");
            migrationBuilder.Sql("DROP SEQUENCE [dbo].[CyberPolicyNumbers];");
            migrationBuilder.Sql("DROP SEQUENCE [dbo].[EmploymentPracticesPolicyNumbers];");
            migrationBuilder.Sql("DROP SEQUENCE [dbo].[DirectorsAndOfficersPolicyNumbers];");
            migrationBuilder.Sql("DROP SEQUENCE [dbo].[MedicalMalpracticePolicyNumbers];");
            migrationBuilder.Sql("DROP SEQUENCE [dbo].[WorkersCompPolicyNumbers];");

            migrationBuilder.DropTable(
                name: "CoverageDefinitions");

            migrationBuilder.DropIndex(
                name: "IX_Policies_ProductLine",
                table: "Policies");

            migrationBuilder.DropColumn(
                name: "ProductLine",
                table: "Policies");
        }
    }
}
