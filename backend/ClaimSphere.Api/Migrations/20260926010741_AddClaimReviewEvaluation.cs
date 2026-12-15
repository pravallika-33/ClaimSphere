using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ClaimSphere.Api.Migrations
{
    /// <inheritdoc />
    public partial class AddClaimReviewEvaluation : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "DecisionType",
                table: "Claims",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "EvaluationCompletedAt",
                table: "Claims",
                type: "datetime2",
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "PayableAmount",
                table: "Claims",
                type: "decimal(18,2)",
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "VerificationCompletedAt",
                table: "Claims",
                type: "datetime2",
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "PayableAmount",
                table: "ClaimCoverages",
                type: "decimal(18,2)",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ReductionReason",
                table: "ClaimCoverages",
                type: "nvarchar(max)",
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "SupportedLossAmount",
                table: "ClaimCoverages",
                type: "decimal(18,2)",
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "VerifiedEstimateAmount",
                table: "ClaimCoverages",
                type: "decimal(18,2)",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "DecisionType",
                table: "Claims");

            migrationBuilder.DropColumn(
                name: "EvaluationCompletedAt",
                table: "Claims");

            migrationBuilder.DropColumn(
                name: "PayableAmount",
                table: "Claims");

            migrationBuilder.DropColumn(
                name: "VerificationCompletedAt",
                table: "Claims");

            migrationBuilder.DropColumn(
                name: "PayableAmount",
                table: "ClaimCoverages");

            migrationBuilder.DropColumn(
                name: "ReductionReason",
                table: "ClaimCoverages");

            migrationBuilder.DropColumn(
                name: "SupportedLossAmount",
                table: "ClaimCoverages");

            migrationBuilder.DropColumn(
                name: "VerifiedEstimateAmount",
                table: "ClaimCoverages");
        }
    }
}
