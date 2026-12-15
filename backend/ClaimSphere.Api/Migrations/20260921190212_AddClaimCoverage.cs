using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ClaimSphere.Api.Migrations
{
    /// <inheritdoc />
    public partial class AddClaimCoverage : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_PolicyCoverages_PolicyId",
                table: "PolicyCoverages");

            migrationBuilder.CreateTable(
                name: "ClaimCoverages",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    ClaimId = table.Column<int>(type: "int", nullable: false),
                    PolicyCoverageId = table.Column<int>(type: "int", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ClaimCoverages", x => x.Id);
                    table.ForeignKey(
                        name: "FK_ClaimCoverages_Claims_ClaimId",
                        column: x => x.ClaimId,
                        principalTable: "Claims",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_ClaimCoverages_PolicyCoverages_PolicyCoverageId",
                        column: x => x.PolicyCoverageId,
                        principalTable: "PolicyCoverages",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_PolicyCoverages_PolicyId_CoverageType",
                table: "PolicyCoverages",
                columns: new[] { "PolicyId", "CoverageType" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_ClaimCoverages_ClaimId",
                table: "ClaimCoverages",
                column: "ClaimId");

            migrationBuilder.CreateIndex(
                name: "IX_ClaimCoverages_PolicyCoverageId",
                table: "ClaimCoverages",
                column: "PolicyCoverageId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "ClaimCoverages");

            migrationBuilder.DropIndex(
                name: "IX_PolicyCoverages_PolicyId_CoverageType",
                table: "PolicyCoverages");

            migrationBuilder.CreateIndex(
                name: "IX_PolicyCoverages_PolicyId",
                table: "PolicyCoverages",
                column: "PolicyId");
        }
    }
}
