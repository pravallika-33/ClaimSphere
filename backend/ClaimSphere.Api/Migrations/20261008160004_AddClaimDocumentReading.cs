using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ClaimSphere.Api.Migrations
{
    /// <inheritdoc />
    public partial class AddClaimDocumentReading : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "LossFromEstimate",
                table: "Claims",
                type: "bit",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<int>(
                name: "RejectedDocumentId",
                table: "ClaimPendingDocuments",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ComparisonJson",
                table: "ClaimDocuments",
                type: "nvarchar(max)",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ExtractedJson",
                table: "ClaimDocuments",
                type: "nvarchar(max)",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "FileHash",
                table: "ClaimDocuments",
                type: "nvarchar(max)",
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "ReadAt",
                table: "ClaimDocuments",
                type: "datetime2",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "ReadCheck",
                table: "ClaimDocuments",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ReadError",
                table: "ClaimDocuments",
                type: "nvarchar(max)",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ReadModel",
                table: "ClaimDocuments",
                type: "nvarchar(max)",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ReadPromptVersion",
                table: "ClaimDocuments",
                type: "nvarchar(max)",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ReadProvider",
                table: "ClaimDocuments",
                type: "nvarchar(max)",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "ReadStatus",
                table: "ClaimDocuments",
                type: "int",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_ClaimPendingDocuments_RejectedDocumentId",
                table: "ClaimPendingDocuments",
                column: "RejectedDocumentId");

            migrationBuilder.AddForeignKey(
                name: "FK_ClaimPendingDocuments_ClaimDocuments_RejectedDocumentId",
                table: "ClaimPendingDocuments",
                column: "RejectedDocumentId",
                principalTable: "ClaimDocuments",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_ClaimPendingDocuments_ClaimDocuments_RejectedDocumentId",
                table: "ClaimPendingDocuments");

            migrationBuilder.DropIndex(
                name: "IX_ClaimPendingDocuments_RejectedDocumentId",
                table: "ClaimPendingDocuments");

            migrationBuilder.DropColumn(
                name: "LossFromEstimate",
                table: "Claims");

            migrationBuilder.DropColumn(
                name: "RejectedDocumentId",
                table: "ClaimPendingDocuments");

            migrationBuilder.DropColumn(
                name: "ComparisonJson",
                table: "ClaimDocuments");

            migrationBuilder.DropColumn(
                name: "ExtractedJson",
                table: "ClaimDocuments");

            migrationBuilder.DropColumn(
                name: "FileHash",
                table: "ClaimDocuments");

            migrationBuilder.DropColumn(
                name: "ReadAt",
                table: "ClaimDocuments");

            migrationBuilder.DropColumn(
                name: "ReadCheck",
                table: "ClaimDocuments");

            migrationBuilder.DropColumn(
                name: "ReadError",
                table: "ClaimDocuments");

            migrationBuilder.DropColumn(
                name: "ReadModel",
                table: "ClaimDocuments");

            migrationBuilder.DropColumn(
                name: "ReadPromptVersion",
                table: "ClaimDocuments");

            migrationBuilder.DropColumn(
                name: "ReadProvider",
                table: "ClaimDocuments");

            migrationBuilder.DropColumn(
                name: "ReadStatus",
                table: "ClaimDocuments");
        }
    }
}
