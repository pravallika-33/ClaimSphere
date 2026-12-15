using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ClaimSphere.Api.Migrations
{
    /// <inheritdoc />
    public partial class Stage6cCreatedAndChangedDates : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTime>(
                name: "CreatedAt",
                table: "WorkersCompClaimDetails",
                type: "datetime2",
                nullable: false,
                defaultValueSql: "SYSUTCDATETIME()");

            migrationBuilder.AddColumn<DateTime>(
                name: "LastChangedAt",
                table: "WorkersCompClaimDetails",
                type: "datetime2",
                nullable: false,
                defaultValueSql: "SYSUTCDATETIME()");

            migrationBuilder.AddColumn<DateTime>(
                name: "CreatedAt",
                table: "Vehicles",
                type: "datetime2",
                nullable: false,
                defaultValueSql: "SYSUTCDATETIME()");

            migrationBuilder.AddColumn<DateTime>(
                name: "LastChangedAt",
                table: "Vehicles",
                type: "datetime2",
                nullable: false,
                defaultValueSql: "SYSUTCDATETIME()");

            migrationBuilder.AddColumn<DateTime>(
                name: "LastChangedAt",
                table: "ThirdPartyClaimants",
                type: "datetime2",
                nullable: false,
                defaultValueSql: "SYSUTCDATETIME()");

            migrationBuilder.AddColumn<DateTime>(
                name: "CreatedAt",
                table: "PropertyClaimDetails",
                type: "datetime2",
                nullable: false,
                defaultValueSql: "SYSUTCDATETIME()");

            migrationBuilder.AddColumn<DateTime>(
                name: "LastChangedAt",
                table: "PropertyClaimDetails",
                type: "datetime2",
                nullable: false,
                defaultValueSql: "SYSUTCDATETIME()");

            migrationBuilder.AddColumn<DateTime>(
                name: "CreatedAt",
                table: "PolicyVehicles",
                type: "datetime2",
                nullable: false,
                defaultValueSql: "SYSUTCDATETIME()");

            migrationBuilder.AddColumn<DateTime>(
                name: "LastChangedAt",
                table: "PolicyVehicles",
                type: "datetime2",
                nullable: false,
                defaultValueSql: "SYSUTCDATETIME()");

            migrationBuilder.AddColumn<DateTime>(
                name: "LastChangedAt",
                table: "PolicyTerms",
                type: "datetime2",
                nullable: false,
                defaultValueSql: "SYSUTCDATETIME()");

            migrationBuilder.AddColumn<DateTime>(
                name: "CreatedAt",
                table: "PolicyCoverages",
                type: "datetime2",
                nullable: false,
                defaultValueSql: "SYSUTCDATETIME()");

            migrationBuilder.AddColumn<DateTime>(
                name: "LastChangedAt",
                table: "PolicyCoverages",
                type: "datetime2",
                nullable: false,
                defaultValueSql: "SYSUTCDATETIME()");

            migrationBuilder.AddColumn<DateTime>(
                name: "CreatedAt",
                table: "Policies",
                type: "datetime2",
                nullable: false,
                defaultValueSql: "SYSUTCDATETIME()");

            migrationBuilder.AddColumn<DateTime>(
                name: "LastChangedAt",
                table: "Policies",
                type: "datetime2",
                nullable: false,
                defaultValueSql: "SYSUTCDATETIME()");

            migrationBuilder.AddColumn<DateTime>(
                name: "CreatedAt",
                table: "LiabilityClaimDetails",
                type: "datetime2",
                nullable: false,
                defaultValueSql: "SYSUTCDATETIME()");

            migrationBuilder.AddColumn<DateTime>(
                name: "LastChangedAt",
                table: "LiabilityClaimDetails",
                type: "datetime2",
                nullable: false,
                defaultValueSql: "SYSUTCDATETIME()");

            migrationBuilder.AddColumn<DateTime>(
                name: "LastChangedAt",
                table: "InsuredProperties",
                type: "datetime2",
                nullable: false,
                defaultValueSql: "SYSUTCDATETIME()");

            migrationBuilder.AddColumn<DateTime>(
                name: "LastChangedAt",
                table: "InsuredBusinesses",
                type: "datetime2",
                nullable: false,
                defaultValueSql: "SYSUTCDATETIME()");

            migrationBuilder.AddColumn<DateTime>(
                name: "CreatedAt",
                table: "EmployeeSpecialties",
                type: "datetime2",
                nullable: false,
                defaultValueSql: "SYSUTCDATETIME()");

            migrationBuilder.AddColumn<DateTime>(
                name: "LastChangedAt",
                table: "EmployeeSpecialties",
                type: "datetime2",
                nullable: false,
                defaultValueSql: "SYSUTCDATETIME()");

            migrationBuilder.AddColumn<DateTime>(
                name: "CreatedAt",
                table: "Employees",
                type: "datetime2",
                nullable: false,
                defaultValueSql: "SYSUTCDATETIME()");

            migrationBuilder.AddColumn<DateTime>(
                name: "LastChangedAt",
                table: "Employees",
                type: "datetime2",
                nullable: false,
                defaultValueSql: "SYSUTCDATETIME()");

            migrationBuilder.AddColumn<DateTime>(
                name: "CreatedAt",
                table: "Customers",
                type: "datetime2",
                nullable: false,
                defaultValueSql: "SYSUTCDATETIME()");

            migrationBuilder.AddColumn<DateTime>(
                name: "LastChangedAt",
                table: "Customers",
                type: "datetime2",
                nullable: false,
                defaultValueSql: "SYSUTCDATETIME()");

            migrationBuilder.AddColumn<DateTime>(
                name: "CreatedAt",
                table: "ClaimSettlements",
                type: "datetime2",
                nullable: false,
                defaultValueSql: "SYSUTCDATETIME()");

            migrationBuilder.AddColumn<DateTime>(
                name: "LastChangedAt",
                table: "ClaimSettlements",
                type: "datetime2",
                nullable: false,
                defaultValueSql: "SYSUTCDATETIME()");

            migrationBuilder.AddColumn<DateTime>(
                name: "DecidedAt",
                table: "Claims",
                type: "datetime2",
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "LastChangedAt",
                table: "Claims",
                type: "datetime2",
                nullable: false,
                defaultValueSql: "SYSUTCDATETIME()");

            migrationBuilder.AddColumn<DateTime>(
                name: "CreatedAt",
                table: "ClaimCoverages",
                type: "datetime2",
                nullable: false,
                defaultValueSql: "SYSUTCDATETIME()");

            migrationBuilder.AddColumn<DateTime>(
                name: "LastChangedAt",
                table: "ClaimCoverages",
                type: "datetime2",
                nullable: false,
                defaultValueSql: "SYSUTCDATETIME()");

            migrationBuilder.AddColumn<DateTime>(
                name: "CreatedAt",
                table: "AutoClaimDetails",
                type: "datetime2",
                nullable: false,
                defaultValueSql: "SYSUTCDATETIME()");

            migrationBuilder.AddColumn<DateTime>(
                name: "LastChangedAt",
                table: "AutoClaimDetails",
                type: "datetime2",
                nullable: false,
                defaultValueSql: "SYSUTCDATETIME()");

            // Rows that existed before stage 6 get the best created date known (else now, the column default):
            // a policy its first term or start date, whichever is earlier; coverages their term; cars and customers
            // their first policy; claim parts their claim; a settlement when it started. Decision dates come from
            // each claim's status history (first Approved or Denied), else from the activity log.
            migrationBuilder.Sql("""
                UPDATE p SET CreatedAt = CASE WHEN x.FirstTerm IS NOT NULL AND x.FirstTerm < CAST(p.EffectiveDate AS datetime2)
                                              THEN x.FirstTerm ELSE CAST(p.EffectiveDate AS datetime2) END
                FROM Policies p CROSS APPLY (SELECT MIN(t.CreatedAt) AS FirstTerm FROM PolicyTerms t WHERE t.PolicyId = p.Id) x;
                UPDATE c SET CreatedAt = t.CreatedAt FROM PolicyCoverages c JOIN PolicyTerms t ON t.Id = c.PolicyTermId;
                UPDATE pv SET CreatedAt = p.CreatedAt FROM PolicyVehicles pv JOIN Policies p ON p.Id = pv.PolicyId;
                UPDATE v SET CreatedAt = x.FirstLink
                FROM Vehicles v CROSS APPLY (SELECT MIN(pv.CreatedAt) AS FirstLink FROM PolicyVehicles pv WHERE pv.VehicleId = v.Id) x
                WHERE x.FirstLink IS NOT NULL;
                UPDATE c SET CreatedAt = x.FirstPolicy
                FROM Customers c CROSS APPLY (SELECT MIN(p.CreatedAt) AS FirstPolicy FROM Policies p WHERE p.CustomerId = c.Id) x
                WHERE x.FirstPolicy IS NOT NULL;
                UPDATE cc SET CreatedAt = c.CreatedAt FROM ClaimCoverages cc JOIN Claims c ON c.Id = cc.ClaimId;
                UPDATE d SET CreatedAt = c.CreatedAt FROM AutoClaimDetails d JOIN Claims c ON c.Id = d.ClaimId;
                UPDATE d SET CreatedAt = c.CreatedAt FROM PropertyClaimDetails d JOIN Claims c ON c.Id = d.ClaimId;
                UPDATE d SET CreatedAt = c.CreatedAt FROM LiabilityClaimDetails d JOIN Claims c ON c.Id = d.ClaimId;
                UPDATE d SET CreatedAt = c.CreatedAt FROM WorkersCompClaimDetails d JOIN Claims c ON c.Id = d.ClaimId;
                UPDATE ClaimSettlements SET CreatedAt = StartedAt;
                UPDATE c SET DecidedAt = x.FirstDecision
                FROM Claims c CROSS APPLY (SELECT MIN(h.ChangedAt) AS FirstDecision FROM ClaimStatusHistory h
                                           WHERE h.ClaimId = c.Id AND h.ToStatus IN (4, 5)) x
                WHERE x.FirstDecision IS NOT NULL;
                -- Claims whose rebuilt history skips the decision (New -> Closed): the decision in the activity log
                -- (11 ClaimDecisionMade, 38 ApprovedAutomatically).
                UPDATE c SET DecidedAt = x.FirstDecision
                FROM Claims c CROSS APPLY (SELECT MIN(a.OccurredAt) AS FirstDecision FROM ActivityLogs a
                                           WHERE a.ClaimId = c.Id AND a.Action IN (11, 38)) x
                WHERE c.DecidedAt IS NULL AND x.FirstDecision IS NOT NULL;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "CreatedAt",
                table: "WorkersCompClaimDetails");

            migrationBuilder.DropColumn(
                name: "LastChangedAt",
                table: "WorkersCompClaimDetails");

            migrationBuilder.DropColumn(
                name: "CreatedAt",
                table: "Vehicles");

            migrationBuilder.DropColumn(
                name: "LastChangedAt",
                table: "Vehicles");

            migrationBuilder.DropColumn(
                name: "LastChangedAt",
                table: "ThirdPartyClaimants");

            migrationBuilder.DropColumn(
                name: "CreatedAt",
                table: "PropertyClaimDetails");

            migrationBuilder.DropColumn(
                name: "LastChangedAt",
                table: "PropertyClaimDetails");

            migrationBuilder.DropColumn(
                name: "CreatedAt",
                table: "PolicyVehicles");

            migrationBuilder.DropColumn(
                name: "LastChangedAt",
                table: "PolicyVehicles");

            migrationBuilder.DropColumn(
                name: "LastChangedAt",
                table: "PolicyTerms");

            migrationBuilder.DropColumn(
                name: "CreatedAt",
                table: "PolicyCoverages");

            migrationBuilder.DropColumn(
                name: "LastChangedAt",
                table: "PolicyCoverages");

            migrationBuilder.DropColumn(
                name: "CreatedAt",
                table: "Policies");

            migrationBuilder.DropColumn(
                name: "LastChangedAt",
                table: "Policies");

            migrationBuilder.DropColumn(
                name: "CreatedAt",
                table: "LiabilityClaimDetails");

            migrationBuilder.DropColumn(
                name: "LastChangedAt",
                table: "LiabilityClaimDetails");

            migrationBuilder.DropColumn(
                name: "LastChangedAt",
                table: "InsuredProperties");

            migrationBuilder.DropColumn(
                name: "LastChangedAt",
                table: "InsuredBusinesses");

            migrationBuilder.DropColumn(
                name: "CreatedAt",
                table: "EmployeeSpecialties");

            migrationBuilder.DropColumn(
                name: "LastChangedAt",
                table: "EmployeeSpecialties");

            migrationBuilder.DropColumn(
                name: "CreatedAt",
                table: "Employees");

            migrationBuilder.DropColumn(
                name: "LastChangedAt",
                table: "Employees");

            migrationBuilder.DropColumn(
                name: "CreatedAt",
                table: "Customers");

            migrationBuilder.DropColumn(
                name: "LastChangedAt",
                table: "Customers");

            migrationBuilder.DropColumn(
                name: "CreatedAt",
                table: "ClaimSettlements");

            migrationBuilder.DropColumn(
                name: "LastChangedAt",
                table: "ClaimSettlements");

            migrationBuilder.DropColumn(
                name: "DecidedAt",
                table: "Claims");

            migrationBuilder.DropColumn(
                name: "LastChangedAt",
                table: "Claims");

            migrationBuilder.DropColumn(
                name: "CreatedAt",
                table: "ClaimCoverages");

            migrationBuilder.DropColumn(
                name: "LastChangedAt",
                table: "ClaimCoverages");

            migrationBuilder.DropColumn(
                name: "CreatedAt",
                table: "AutoClaimDetails");

            migrationBuilder.DropColumn(
                name: "LastChangedAt",
                table: "AutoClaimDetails");
        }
    }
}
