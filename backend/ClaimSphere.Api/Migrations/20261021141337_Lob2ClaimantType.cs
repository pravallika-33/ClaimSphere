using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ClaimSphere.Api.Migrations
{
    /// <summary>
    /// LOB Phase 2: who is claiming. Claims get ClaimantType (0 = Insured, the policyholder: every
    /// existing claim) and an optional link to ThirdPartyClaimants, the new table for claimants who
    /// aren't the policyholder (Liability, from Phase 7). Additive only.
    /// </summary>
    public partial class Lob2ClaimantType : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "ClaimantType",
                table: "Claims",
                type: "int",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<int>(
                name: "ThirdPartyClaimantId",
                table: "Claims",
                type: "int",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "ThirdPartyClaimants",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    Name = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                    Email = table.Column<string>(type: "nvarchar(256)", maxLength: 256, nullable: true),
                    Phone = table.Column<string>(type: "nvarchar(40)", maxLength: 40, nullable: true),
                    Address = table.Column<string>(type: "nvarchar(300)", maxLength: 300, nullable: true),
                    RepresentedByAttorney = table.Column<bool>(type: "bit", nullable: false),
                    AttorneyName = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: true),
                    AttorneyContact = table.Column<string>(type: "nvarchar(300)", maxLength: 300, nullable: true),
                    DemandAmount = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: true),
                    CreatedAt = table.Column<DateTime>(type: "datetime2", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ThirdPartyClaimants", x => x.Id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_Claims_ThirdPartyClaimantId",
                table: "Claims",
                column: "ThirdPartyClaimantId");

            migrationBuilder.AddForeignKey(
                name: "FK_Claims_ThirdPartyClaimants_ThirdPartyClaimantId",
                table: "Claims",
                column: "ThirdPartyClaimantId",
                principalTable: "ThirdPartyClaimants",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_Claims_ThirdPartyClaimants_ThirdPartyClaimantId",
                table: "Claims");

            migrationBuilder.DropTable(
                name: "ThirdPartyClaimants");

            migrationBuilder.DropIndex(
                name: "IX_Claims_ThirdPartyClaimantId",
                table: "Claims");

            migrationBuilder.DropColumn(
                name: "ClaimantType",
                table: "Claims");

            migrationBuilder.DropColumn(
                name: "ThirdPartyClaimantId",
                table: "Claims");
        }
    }
}
