using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ClaimSphere.Api.Migrations
{
    /// <summary>
    /// Phase 1 numbering: policies become PA01, PA02… (all existing policies are Auto) and claims CL01,
    /// CL02…, renumbered in Id order. The old numbers (POL-…, CLM-…) are kept in the Legacy columns so
    /// documents, emails and links that show them still lead to the right record. Three SQL Server
    /// sequences (no cache) hand out the next numbers. Down puts the old numbers back.
    /// </summary>
    public partial class Phase1Numbering : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // 1. Keep every current number as the legacy number.
            migrationBuilder.AddColumn<string>(
                name: "LegacyPolicyNumber",
                table: "Policies",
                type: "nvarchar(20)",
                maxLength: 20,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "LegacyClaimNumber",
                table: "Claims",
                type: "nvarchar(20)",
                maxLength: 20,
                nullable: true);

            migrationBuilder.Sql("UPDATE Policies SET LegacyPolicyNumber = PolicyNumber;");
            migrationBuilder.Sql("UPDATE Claims SET LegacyClaimNumber = ClaimNumber;");

            // 2. Sized number columns, so they can be indexed (no current number is longer than 8).
            migrationBuilder.AlterColumn<string>(
                name: "PolicyNumber",
                table: "Policies",
                type: "nvarchar(20)",
                maxLength: 20,
                nullable: false,
                oldClrType: typeof(string),
                oldType: "nvarchar(max)");

            migrationBuilder.AlterColumn<string>(
                name: "ClaimNumber",
                table: "Claims",
                type: "nvarchar(20)",
                maxLength: 20,
                nullable: false,
                oldClrType: typeof(string),
                oldType: "nvarchar(max)");

            // 3. Renumber in Id order: at least two digits, then growing (PA09, PA10, PA100).
            migrationBuilder.Sql(@"
WITH numbered AS (SELECT Id, ROW_NUMBER() OVER (ORDER BY Id) AS n FROM Policies)
UPDATE p SET PolicyNumber = 'PA' + CASE WHEN n < 10 THEN '0' ELSE '' END + CAST(n AS nvarchar(10))
FROM Policies p JOIN numbered ON numbered.Id = p.Id;");

            migrationBuilder.Sql(@"
WITH numbered AS (SELECT Id, ROW_NUMBER() OVER (ORDER BY Id) AS n FROM Claims)
UPDATE c SET ClaimNumber = 'CL' + CASE WHEN n < 10 THEN '0' ELSE '' END + CAST(n AS nvarchar(10))
FROM Claims c JOIN numbered ON numbered.Id = c.Id;");

            // 4. The counters continue after the renumbered records.
            migrationBuilder.Sql("CREATE SEQUENCE [dbo].[AutoPolicyNumbers] AS int START WITH 1 INCREMENT BY 1 NO CACHE;");
            migrationBuilder.Sql("CREATE SEQUENCE [dbo].[HomePolicyNumbers] AS int START WITH 1 INCREMENT BY 1 NO CACHE;");
            migrationBuilder.Sql("CREATE SEQUENCE [dbo].[ClaimNumbers] AS int START WITH 1 INCREMENT BY 1 NO CACHE;");
            migrationBuilder.Sql(@"
DECLARE @sql nvarchar(200);
SET @sql = N'ALTER SEQUENCE [dbo].[AutoPolicyNumbers] RESTART WITH ' + CAST((SELECT COUNT(*) FROM Policies) + 1 AS nvarchar(10));
EXEC (@sql);
SET @sql = N'ALTER SEQUENCE [dbo].[ClaimNumbers] RESTART WITH ' + CAST((SELECT COUNT(*) FROM Claims) + 1 AS nvarchar(10));
EXEC (@sql);");

            // 5. Numbers and legacy numbers are unique.
            migrationBuilder.CreateIndex(
                name: "IX_Policies_PolicyNumber",
                table: "Policies",
                column: "PolicyNumber",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Policies_LegacyPolicyNumber",
                table: "Policies",
                column: "LegacyPolicyNumber",
                unique: true,
                filter: "[LegacyPolicyNumber] IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_Claims_ClaimNumber",
                table: "Claims",
                column: "ClaimNumber",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Claims_LegacyClaimNumber",
                table: "Claims",
                column: "LegacyClaimNumber",
                unique: true,
                filter: "[LegacyClaimNumber] IS NOT NULL");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_Policies_LegacyPolicyNumber",
                table: "Policies");

            migrationBuilder.DropIndex(
                name: "IX_Policies_PolicyNumber",
                table: "Policies");

            migrationBuilder.DropIndex(
                name: "IX_Claims_ClaimNumber",
                table: "Claims");

            migrationBuilder.DropIndex(
                name: "IX_Claims_LegacyClaimNumber",
                table: "Claims");

            migrationBuilder.Sql("DROP SEQUENCE [dbo].[AutoPolicyNumbers];");
            migrationBuilder.Sql("DROP SEQUENCE [dbo].[HomePolicyNumbers];");
            migrationBuilder.Sql("DROP SEQUENCE [dbo].[ClaimNumbers];");

            // Records that existed before get their old numbers back; newer ones keep PA/CL numbers.
            migrationBuilder.Sql("UPDATE Policies SET PolicyNumber = LegacyPolicyNumber WHERE LegacyPolicyNumber IS NOT NULL;");
            migrationBuilder.Sql("UPDATE Claims SET ClaimNumber = LegacyClaimNumber WHERE LegacyClaimNumber IS NOT NULL;");

            migrationBuilder.DropColumn(
                name: "LegacyPolicyNumber",
                table: "Policies");

            migrationBuilder.DropColumn(
                name: "LegacyClaimNumber",
                table: "Claims");

            migrationBuilder.AlterColumn<string>(
                name: "PolicyNumber",
                table: "Policies",
                type: "nvarchar(max)",
                nullable: false,
                oldClrType: typeof(string),
                oldType: "nvarchar(20)",
                oldMaxLength: 20);

            migrationBuilder.AlterColumn<string>(
                name: "ClaimNumber",
                table: "Claims",
                type: "nvarchar(max)",
                nullable: false,
                oldClrType: typeof(string),
                oldType: "nvarchar(20)",
                oldMaxLength: 20);
        }
    }
}
