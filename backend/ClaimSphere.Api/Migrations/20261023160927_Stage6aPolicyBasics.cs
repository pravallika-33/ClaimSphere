using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ClaimSphere.Api.Migrations
{
    /// <inheritdoc />
    public partial class Stage6aPolicyBasics : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "TermType",
                table: "PolicyTerms",
                type: "int",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<DateOnly>(
                name: "CancelledOn",
                table: "Policies",
                type: "date",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "EndReason",
                table: "Policies",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "State",
                table: "Policies",
                type: "nvarchar(2)",
                maxLength: 2,
                nullable: false,
                defaultValue: "");

            migrationBuilder.AddColumn<int>(
                name: "Status",
                table: "Policies",
                type: "int",
                nullable: false,
                defaultValue: 0);

            // Existing policies: the state of their home or business, else New Jersey (every demo address is
            // there; decision 6.1). Every policy is Active until the expiry job sees its last term has ended.
            // Later terms of a policy are renewals.
            migrationBuilder.Sql("""
                UPDATE p SET State = COALESCE(
                    (SELECT TOP 1 h.State FROM InsuredProperties h WHERE h.PolicyId = p.Id),
                    (SELECT TOP 1 b.State FROM InsuredBusinesses b WHERE b.PolicyId = p.Id),
                    'NJ')
                FROM Policies p;
                UPDATE PolicyTerms SET TermType = 1 WHERE TermNumber > 1;
                """);

            migrationBuilder.CreateIndex(
                name: "IX_Policies_Status",
                table: "Policies",
                column: "Status");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_Policies_Status",
                table: "Policies");

            migrationBuilder.DropColumn(
                name: "TermType",
                table: "PolicyTerms");

            migrationBuilder.DropColumn(
                name: "CancelledOn",
                table: "Policies");

            migrationBuilder.DropColumn(
                name: "EndReason",
                table: "Policies");

            migrationBuilder.DropColumn(
                name: "State",
                table: "Policies");

            migrationBuilder.DropColumn(
                name: "Status",
                table: "Policies");
        }
    }
}
