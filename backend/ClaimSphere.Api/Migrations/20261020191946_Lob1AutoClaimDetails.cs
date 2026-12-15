using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ClaimSphere.Api.Migrations
{
    /// <summary>
    /// LOB Phase 1: the Auto family's claim details (the car, the four incident facts and the damaged
    /// area) move from Claims into their own table, AutoClaimDetails, one row per claim. Order matters:
    /// the table is created, every claim's values are copied, the copy is checked (the migration stops
    /// and rolls back if any claim is missing or differs), and only then are the old columns dropped.
    /// Down copies the values back; it refuses while any claim has no Auto details (a non-Auto claim).
    /// </summary>
    public partial class Lob1AutoClaimDetails : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // 1. The new table.
            migrationBuilder.CreateTable(
                name: "AutoClaimDetails",
                columns: table => new
                {
                    ClaimId = table.Column<int>(type: "int", nullable: false),
                    VehicleId = table.Column<int>(type: "int", nullable: false),
                    OwnVehicleDamaged = table.Column<bool>(type: "bit", nullable: false),
                    OtherPropertyDamaged = table.Column<bool>(type: "bit", nullable: false),
                    OtherPersonInjured = table.Column<bool>(type: "bit", nullable: false),
                    NeededTowingOrRental = table.Column<bool>(type: "bit", nullable: false),
                    DamagedArea = table.Column<string>(type: "nvarchar(max)", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AutoClaimDetails", x => x.ClaimId);
                    table.ForeignKey(
                        name: "FK_AutoClaimDetails_Claims_ClaimId",
                        column: x => x.ClaimId,
                        principalTable: "Claims",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_AutoClaimDetails_Vehicles_VehicleId",
                        column: x => x.VehicleId,
                        principalTable: "Vehicles",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_AutoClaimDetails_VehicleId",
                table: "AutoClaimDetails",
                column: "VehicleId");

            // 2. Every existing claim is an Auto claim: copy its values across.
            migrationBuilder.Sql(@"
INSERT INTO AutoClaimDetails (ClaimId, VehicleId, OwnVehicleDamaged, OtherPropertyDamaged, OtherPersonInjured, NeededTowingOrRental, DamagedArea)
SELECT Id, VehicleId, OwnVehicleDamaged, OtherPropertyDamaged, OtherPersonInjured, NeededTowingOrRental, DamagedArea
FROM Claims;");

            // 3. Check the copy before anything is dropped: one identical row per claim.
            migrationBuilder.Sql(@"
IF EXISTS (
    SELECT 1 FROM Claims c LEFT JOIN AutoClaimDetails a ON a.ClaimId = c.Id
    WHERE a.ClaimId IS NULL OR a.VehicleId <> c.VehicleId
       OR a.OwnVehicleDamaged <> c.OwnVehicleDamaged OR a.OtherPropertyDamaged <> c.OtherPropertyDamaged
       OR a.OtherPersonInjured <> c.OtherPersonInjured OR a.NeededTowingOrRental <> c.NeededTowingOrRental
       OR ISNULL(a.DamagedArea, N'<null>') <> ISNULL(c.DamagedArea, N'<null>'))
   OR (SELECT COUNT(*) FROM AutoClaimDetails) <> (SELECT COUNT(*) FROM Claims)
    THROW 50001, 'Lob1AutoClaimDetails: the copy into AutoClaimDetails does not match Claims; nothing was changed.', 1;");

            // 4. Only now: the old columns go.
            migrationBuilder.DropForeignKey(
                name: "FK_Claims_Vehicles_VehicleId",
                table: "Claims");

            migrationBuilder.DropIndex(
                name: "IX_Claims_VehicleId",
                table: "Claims");

            migrationBuilder.DropColumn(name: "DamagedArea", table: "Claims");
            migrationBuilder.DropColumn(name: "NeededTowingOrRental", table: "Claims");
            migrationBuilder.DropColumn(name: "OtherPersonInjured", table: "Claims");
            migrationBuilder.DropColumn(name: "OtherPropertyDamaged", table: "Claims");
            migrationBuilder.DropColumn(name: "OwnVehicleDamaged", table: "Claims");
            migrationBuilder.DropColumn(name: "VehicleId", table: "Claims");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(@"
IF EXISTS (SELECT 1 FROM Claims c LEFT JOIN AutoClaimDetails a ON a.ClaimId = c.Id WHERE a.ClaimId IS NULL)
    THROW 50002, 'Lob1AutoClaimDetails Down: some claims have no Auto details (non-Auto claims); they cannot go back onto Claims.', 1;");

            migrationBuilder.AddColumn<string>(name: "DamagedArea", table: "Claims", type: "nvarchar(max)", nullable: true);
            migrationBuilder.AddColumn<bool>(name: "NeededTowingOrRental", table: "Claims", type: "bit", nullable: false, defaultValue: false);
            migrationBuilder.AddColumn<bool>(name: "OtherPersonInjured", table: "Claims", type: "bit", nullable: false, defaultValue: false);
            migrationBuilder.AddColumn<bool>(name: "OtherPropertyDamaged", table: "Claims", type: "bit", nullable: false, defaultValue: false);
            migrationBuilder.AddColumn<bool>(name: "OwnVehicleDamaged", table: "Claims", type: "bit", nullable: false, defaultValue: false);
            migrationBuilder.AddColumn<int>(name: "VehicleId", table: "Claims", type: "int", nullable: false, defaultValue: 0);

            migrationBuilder.Sql(@"
UPDATE c SET c.VehicleId = a.VehicleId, c.OwnVehicleDamaged = a.OwnVehicleDamaged, c.OtherPropertyDamaged = a.OtherPropertyDamaged,
    c.OtherPersonInjured = a.OtherPersonInjured, c.NeededTowingOrRental = a.NeededTowingOrRental, c.DamagedArea = a.DamagedArea
FROM Claims c JOIN AutoClaimDetails a ON a.ClaimId = c.Id;");

            migrationBuilder.CreateIndex(
                name: "IX_Claims_VehicleId",
                table: "Claims",
                column: "VehicleId");

            migrationBuilder.AddForeignKey(
                name: "FK_Claims_Vehicles_VehicleId",
                table: "Claims",
                column: "VehicleId",
                principalTable: "Vehicles",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.DropTable(name: "AutoClaimDetails");
        }
    }
}
