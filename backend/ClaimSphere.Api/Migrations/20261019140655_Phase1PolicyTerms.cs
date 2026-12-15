using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ClaimSphere.Api.Migrations
{
    /// <summary>
    /// Phase 1 policy terms, additive only: every existing policy gets Term 1 with its current dates,
    /// and its coverage rows and claims are linked to that term. The policy's own dates and the old
    /// coverage index stay until the code reads terms (Phase1PolicyTermsCleanup). Down removes the
    /// terms again; nothing else changes.
    /// </summary>
    public partial class Phase1PolicyTerms : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // 1. The terms table, then Term 1 for every policy.
            migrationBuilder.CreateTable(
                name: "PolicyTerms",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    PolicyId = table.Column<int>(type: "int", nullable: false),
                    TermNumber = table.Column<int>(type: "int", nullable: false),
                    EffectiveDate = table.Column<DateOnly>(type: "date", nullable: false),
                    ExpirationDate = table.Column<DateOnly>(type: "date", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "datetime2", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PolicyTerms", x => x.Id);
                    table.UniqueConstraint("AK_PolicyTerms_Id_PolicyId", x => new { x.Id, x.PolicyId });
                    table.CheckConstraint("CK_PolicyTerms_Dates", "[ExpirationDate] > [EffectiveDate]");
                    table.ForeignKey(
                        name: "FK_PolicyTerms_Policies_PolicyId",
                        column: x => x.PolicyId,
                        principalTable: "Policies",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.Sql(@"
INSERT INTO PolicyTerms (PolicyId, TermNumber, EffectiveDate, ExpirationDate, CreatedAt)
SELECT Id, 1, EffectiveDate, ExpirationDate, SYSUTCDATETIME() FROM Policies;");

            // 2. Coverage rows belong to their policy's Term 1.
            migrationBuilder.AddColumn<int>(
                name: "PolicyTermId",
                table: "PolicyCoverages",
                type: "int",
                nullable: true);

            migrationBuilder.Sql(@"
UPDATE pc SET PolicyTermId = t.Id
FROM PolicyCoverages pc JOIN PolicyTerms t ON t.PolicyId = pc.PolicyId AND t.TermNumber = 1;");

            migrationBuilder.AlterColumn<int>(
                name: "PolicyTermId",
                table: "PolicyCoverages",
                type: "int",
                nullable: false,
                oldClrType: typeof(int),
                oldType: "int",
                oldNullable: true);

            // 3. Claims belong to their policy's Term 1 (each policy has only that term so far).
            migrationBuilder.AddColumn<int>(
                name: "PolicyTermId",
                table: "Claims",
                type: "int",
                nullable: true);

            migrationBuilder.Sql(@"
UPDATE c SET PolicyTermId = t.Id
FROM Claims c JOIN PolicyTerms t ON t.PolicyId = c.PolicyId AND t.TermNumber = 1;");

            migrationBuilder.AlterColumn<int>(
                name: "PolicyTermId",
                table: "Claims",
                type: "int",
                nullable: false,
                oldClrType: typeof(int),
                oldType: "int",
                oldNullable: true);

            // 4. Keys and indexes: one term number per policy, one row per coverage type per term, and a
            // claim's term must be one of its own policy's terms.
            migrationBuilder.CreateIndex(
                name: "IX_PolicyTerms_PolicyId_TermNumber",
                table: "PolicyTerms",
                columns: new[] { "PolicyId", "TermNumber" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_PolicyCoverages_PolicyTermId_CoverageType",
                table: "PolicyCoverages",
                columns: new[] { "PolicyTermId", "CoverageType" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Claims_PolicyTermId_PolicyId",
                table: "Claims",
                columns: new[] { "PolicyTermId", "PolicyId" });

            migrationBuilder.AddForeignKey(
                name: "FK_PolicyCoverages_PolicyTerms_PolicyTermId",
                table: "PolicyCoverages",
                column: "PolicyTermId",
                principalTable: "PolicyTerms",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_Claims_PolicyTerms_PolicyTermId_PolicyId",
                table: "Claims",
                columns: new[] { "PolicyTermId", "PolicyId" },
                principalTable: "PolicyTerms",
                principalColumns: new[] { "Id", "PolicyId" },
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_Claims_PolicyTerms_PolicyTermId_PolicyId",
                table: "Claims");

            migrationBuilder.DropForeignKey(
                name: "FK_PolicyCoverages_PolicyTerms_PolicyTermId",
                table: "PolicyCoverages");

            migrationBuilder.DropIndex(
                name: "IX_PolicyCoverages_PolicyTermId_CoverageType",
                table: "PolicyCoverages");

            migrationBuilder.DropIndex(
                name: "IX_Claims_PolicyTermId_PolicyId",
                table: "Claims");

            migrationBuilder.DropColumn(
                name: "PolicyTermId",
                table: "PolicyCoverages");

            migrationBuilder.DropColumn(
                name: "PolicyTermId",
                table: "Claims");

            migrationBuilder.DropTable(
                name: "PolicyTerms");
        }
    }
}
