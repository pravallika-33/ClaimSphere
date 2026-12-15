using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ClaimSphere.Api.Migrations
{
    /// <inheritdoc />
    public partial class AddMultiTypeInfoRequestsAndDocumentLinks : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "RequestedDocumentType",
                table: "InformationRequests");

            migrationBuilder.AddColumn<string>(
                name: "RequestedDocumentTypes",
                table: "InformationRequests",
                type: "nvarchar(max)",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "InformationRequestId",
                table: "ClaimDocuments",
                type: "int",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_ClaimDocuments_InformationRequestId",
                table: "ClaimDocuments",
                column: "InformationRequestId");

            migrationBuilder.AddForeignKey(
                name: "FK_ClaimDocuments_InformationRequests_InformationRequestId",
                table: "ClaimDocuments",
                column: "InformationRequestId",
                principalTable: "InformationRequests",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_ClaimDocuments_InformationRequests_InformationRequestId",
                table: "ClaimDocuments");

            migrationBuilder.DropIndex(
                name: "IX_ClaimDocuments_InformationRequestId",
                table: "ClaimDocuments");

            migrationBuilder.DropColumn(
                name: "RequestedDocumentTypes",
                table: "InformationRequests");

            migrationBuilder.DropColumn(
                name: "InformationRequestId",
                table: "ClaimDocuments");

            migrationBuilder.AddColumn<int>(
                name: "RequestedDocumentType",
                table: "InformationRequests",
                type: "int",
                nullable: true);
        }
    }
}
