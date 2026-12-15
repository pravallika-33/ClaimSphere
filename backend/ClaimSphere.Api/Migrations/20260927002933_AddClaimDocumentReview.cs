using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ClaimSphere.Api.Migrations
{
    /// <inheritdoc />
    public partial class AddClaimDocumentReview : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // Every document that exists before this migration was uploaded by the customer,
            // who always sees their own uploads — so existing rows backfill to true. New rows
            // always get an explicit value from the application (adjuster uploads default false).
            migrationBuilder.AddColumn<bool>(
                name: "IsVisibleToCustomer",
                table: "ClaimDocuments",
                type: "bit",
                nullable: false,
                defaultValue: true);

            migrationBuilder.AddColumn<string>(
                name: "ReviewNote",
                table: "ClaimDocuments",
                type: "nvarchar(max)",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "ReviewStatus",
                table: "ClaimDocuments",
                type: "int",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<DateTime>(
                name: "ReviewedAt",
                table: "ClaimDocuments",
                type: "datetime2",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "ReviewedByEmployeeId",
                table: "ClaimDocuments",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "UploadedByEmployeeId",
                table: "ClaimDocuments",
                type: "int",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_ClaimDocuments_ReviewedByEmployeeId",
                table: "ClaimDocuments",
                column: "ReviewedByEmployeeId");

            migrationBuilder.CreateIndex(
                name: "IX_ClaimDocuments_UploadedByEmployeeId",
                table: "ClaimDocuments",
                column: "UploadedByEmployeeId");

            migrationBuilder.AddForeignKey(
                name: "FK_ClaimDocuments_Employees_ReviewedByEmployeeId",
                table: "ClaimDocuments",
                column: "ReviewedByEmployeeId",
                principalTable: "Employees",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_ClaimDocuments_Employees_UploadedByEmployeeId",
                table: "ClaimDocuments",
                column: "UploadedByEmployeeId",
                principalTable: "Employees",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_ClaimDocuments_Employees_ReviewedByEmployeeId",
                table: "ClaimDocuments");

            migrationBuilder.DropForeignKey(
                name: "FK_ClaimDocuments_Employees_UploadedByEmployeeId",
                table: "ClaimDocuments");

            migrationBuilder.DropIndex(
                name: "IX_ClaimDocuments_ReviewedByEmployeeId",
                table: "ClaimDocuments");

            migrationBuilder.DropIndex(
                name: "IX_ClaimDocuments_UploadedByEmployeeId",
                table: "ClaimDocuments");

            migrationBuilder.DropColumn(
                name: "IsVisibleToCustomer",
                table: "ClaimDocuments");

            migrationBuilder.DropColumn(
                name: "ReviewNote",
                table: "ClaimDocuments");

            migrationBuilder.DropColumn(
                name: "ReviewStatus",
                table: "ClaimDocuments");

            migrationBuilder.DropColumn(
                name: "ReviewedAt",
                table: "ClaimDocuments");

            migrationBuilder.DropColumn(
                name: "ReviewedByEmployeeId",
                table: "ClaimDocuments");

            migrationBuilder.DropColumn(
                name: "UploadedByEmployeeId",
                table: "ClaimDocuments");
        }
    }
}
