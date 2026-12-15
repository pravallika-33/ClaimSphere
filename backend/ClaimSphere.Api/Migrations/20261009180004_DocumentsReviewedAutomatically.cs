using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ClaimSphere.Api.Migrations
{
    /// <inheritdoc />
    public partial class DocumentsReviewedAutomatically : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "ReviewedAutomatically",
                table: "ClaimDocuments",
                type: "bit",
                nullable: false,
                defaultValue: false);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "ReviewedAutomatically",
                table: "ClaimDocuments");
        }
    }
}
