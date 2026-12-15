using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ClaimSphere.Api.Migrations
{
    /// <inheritdoc />
    public partial class AddIncidentFacts : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "SelectedCoverageIds",
                table: "ClaimDrafts");

            migrationBuilder.AddColumn<bool>(
                name: "NeededTowingOrRental",
                table: "Claims",
                type: "bit",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<bool>(
                name: "OtherPersonInjured",
                table: "Claims",
                type: "bit",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<bool>(
                name: "OtherPropertyDamaged",
                table: "Claims",
                type: "bit",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<bool>(
                name: "OwnVehicleDamaged",
                table: "Claims",
                type: "bit",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<bool>(
                name: "NeededTowingOrRental",
                table: "ClaimDrafts",
                type: "bit",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<bool>(
                name: "OtherPersonInjured",
                table: "ClaimDrafts",
                type: "bit",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<bool>(
                name: "OtherPropertyDamaged",
                table: "ClaimDrafts",
                type: "bit",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<bool>(
                name: "OwnVehicleDamaged",
                table: "ClaimDrafts",
                type: "bit",
                nullable: false,
                defaultValue: false);

            // Existing claims predate incident facts: derive each one's facts from the
            // coverages it was already filed under (Collision/Comprehensive = own vehicle
            // damaged, PD = other property, BI = someone injured, Roadside = towing/rental).
            migrationBuilder.Sql(@"
UPDATE c SET
    OwnVehicleDamaged    = CASE WHEN EXISTS (SELECT 1 FROM ClaimCoverages cc JOIN PolicyCoverages pc ON pc.Id = cc.PolicyCoverageId WHERE cc.ClaimId = c.Id AND pc.CoverageType IN (0, 1)) THEN 1 ELSE 0 END,
    OtherPropertyDamaged = CASE WHEN EXISTS (SELECT 1 FROM ClaimCoverages cc JOIN PolicyCoverages pc ON pc.Id = cc.PolicyCoverageId WHERE cc.ClaimId = c.Id AND pc.CoverageType = 2) THEN 1 ELSE 0 END,
    OtherPersonInjured   = CASE WHEN EXISTS (SELECT 1 FROM ClaimCoverages cc JOIN PolicyCoverages pc ON pc.Id = cc.PolicyCoverageId WHERE cc.ClaimId = c.Id AND pc.CoverageType = 3) THEN 1 ELSE 0 END,
    NeededTowingOrRental = CASE WHEN EXISTS (SELECT 1 FROM ClaimCoverages cc JOIN PolicyCoverages pc ON pc.Id = cc.PolicyCoverageId WHERE cc.ClaimId = c.Id AND pc.CoverageType = 4) THEN 1 ELSE 0 END
FROM Claims c;");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "NeededTowingOrRental",
                table: "Claims");

            migrationBuilder.DropColumn(
                name: "OtherPersonInjured",
                table: "Claims");

            migrationBuilder.DropColumn(
                name: "OtherPropertyDamaged",
                table: "Claims");

            migrationBuilder.DropColumn(
                name: "OwnVehicleDamaged",
                table: "Claims");

            migrationBuilder.DropColumn(
                name: "NeededTowingOrRental",
                table: "ClaimDrafts");

            migrationBuilder.DropColumn(
                name: "OtherPersonInjured",
                table: "ClaimDrafts");

            migrationBuilder.DropColumn(
                name: "OtherPropertyDamaged",
                table: "ClaimDrafts");

            migrationBuilder.DropColumn(
                name: "OwnVehicleDamaged",
                table: "ClaimDrafts");

            migrationBuilder.AddColumn<string>(
                name: "SelectedCoverageIds",
                table: "ClaimDrafts",
                type: "nvarchar(max)",
                nullable: true);
        }
    }
}
