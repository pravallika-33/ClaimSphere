using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ClaimSphere.Api.Migrations
{
    /// <inheritdoc />
    public partial class Stage8aGenerationRuns : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "GenerationRunId",
                table: "Policies",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "GenerationRunId",
                table: "Employees",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "GenerationRunId",
                table: "Customers",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "GenerationRunId",
                table: "Claims",
                type: "int",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "DataGenerationRuns",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    Seed = table.Column<int>(type: "int", nullable: false),
                    Customers = table.Column<int>(type: "int", nullable: false),
                    UpToDate = table.Column<DateOnly>(type: "date", nullable: false),
                    StartedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                    FinishedAt = table.Column<DateTime>(type: "datetime2", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_DataGenerationRuns", x => x.Id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_Policies_GenerationRunId",
                table: "Policies",
                column: "GenerationRunId");

            migrationBuilder.CreateIndex(
                name: "IX_Employees_GenerationRunId",
                table: "Employees",
                column: "GenerationRunId");

            migrationBuilder.CreateIndex(
                name: "IX_Customers_GenerationRunId",
                table: "Customers",
                column: "GenerationRunId");

            migrationBuilder.CreateIndex(
                name: "IX_Claims_GenerationRunId",
                table: "Claims",
                column: "GenerationRunId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "DataGenerationRuns");

            migrationBuilder.DropIndex(
                name: "IX_Policies_GenerationRunId",
                table: "Policies");

            migrationBuilder.DropIndex(
                name: "IX_Employees_GenerationRunId",
                table: "Employees");

            migrationBuilder.DropIndex(
                name: "IX_Customers_GenerationRunId",
                table: "Customers");

            migrationBuilder.DropIndex(
                name: "IX_Claims_GenerationRunId",
                table: "Claims");

            migrationBuilder.DropColumn(
                name: "GenerationRunId",
                table: "Policies");

            migrationBuilder.DropColumn(
                name: "GenerationRunId",
                table: "Employees");

            migrationBuilder.DropColumn(
                name: "GenerationRunId",
                table: "Customers");

            migrationBuilder.DropColumn(
                name: "GenerationRunId",
                table: "Claims");
        }
    }
}
