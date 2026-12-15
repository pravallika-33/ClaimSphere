using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ClaimSphere.Api.Migrations
{
    /// <inheritdoc />
    public partial class AddDraftDocumentReading : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "ExtractedJson",
                table: "ClaimDraftDocuments",
                type: "nvarchar(max)",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "FileHash",
                table: "ClaimDraftDocuments",
                type: "nvarchar(max)",
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "ReadAt",
                table: "ClaimDraftDocuments",
                type: "datetime2",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ReadError",
                table: "ClaimDraftDocuments",
                type: "nvarchar(max)",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ReadModel",
                table: "ClaimDraftDocuments",
                type: "nvarchar(max)",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ReadPromptVersion",
                table: "ClaimDraftDocuments",
                type: "nvarchar(max)",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ReadProvider",
                table: "ClaimDraftDocuments",
                type: "nvarchar(max)",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "ReadStatus",
                table: "ClaimDraftDocuments",
                type: "int",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "AiUsageRecords",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    CustomerId = table.Column<int>(type: "int", nullable: false),
                    Task = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "datetime2", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AiUsageRecords", x => x.Id);
                    table.ForeignKey(
                        name: "FK_AiUsageRecords_Customers_CustomerId",
                        column: x => x.CustomerId,
                        principalTable: "Customers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_AiUsageRecords_CustomerId_CreatedAt",
                table: "AiUsageRecords",
                columns: new[] { "CustomerId", "CreatedAt" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "AiUsageRecords");

            migrationBuilder.DropColumn(
                name: "ExtractedJson",
                table: "ClaimDraftDocuments");

            migrationBuilder.DropColumn(
                name: "FileHash",
                table: "ClaimDraftDocuments");

            migrationBuilder.DropColumn(
                name: "ReadAt",
                table: "ClaimDraftDocuments");

            migrationBuilder.DropColumn(
                name: "ReadError",
                table: "ClaimDraftDocuments");

            migrationBuilder.DropColumn(
                name: "ReadModel",
                table: "ClaimDraftDocuments");

            migrationBuilder.DropColumn(
                name: "ReadPromptVersion",
                table: "ClaimDraftDocuments");

            migrationBuilder.DropColumn(
                name: "ReadProvider",
                table: "ClaimDraftDocuments");

            migrationBuilder.DropColumn(
                name: "ReadStatus",
                table: "ClaimDraftDocuments");
        }
    }
}
