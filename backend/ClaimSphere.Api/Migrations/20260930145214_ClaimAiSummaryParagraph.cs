using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ClaimSphere.Api.Migrations
{
    /// <inheritdoc />
    public partial class ClaimAiSummaryParagraph : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.RenameColumn(
                name: "PointsJson",
                table: "ClaimAiSummaries",
                newName: "SummaryText");

            // Earlier summaries were JSON lists of points: join them into one paragraph.
            migrationBuilder.Sql(
                "UPDATE ClaimAiSummaries SET SummaryText = " +
                "(SELECT STRING_AGG(CAST([value] AS nvarchar(max)), ' ') FROM OPENJSON(SummaryText)) " +
                "WHERE ISJSON(SummaryText) = 1 AND LEFT(LTRIM(SummaryText), 1) = '['");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.RenameColumn(
                name: "SummaryText",
                table: "ClaimAiSummaries",
                newName: "PointsJson");
        }
    }
}
