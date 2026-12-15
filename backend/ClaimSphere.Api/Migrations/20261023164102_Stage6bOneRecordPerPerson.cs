using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ClaimSphere.Api.Migrations
{
    /// <inheritdoc />
    public partial class Stage6bOneRecordPerPerson : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // The email column becomes indexable (256 characters). Stop, changing nothing, if any email is longer.
            migrationBuilder.Sql("""
                IF EXISTS (SELECT 1 FROM Customers WHERE LEN(Email) > 256)
                    THROW 50001, 'A customer email is longer than 256 characters; shorten it before this migration.', 1;
                """);

            migrationBuilder.AlterColumn<string>(
                name: "Email",
                table: "Customers",
                type: "nvarchar(256)",
                maxLength: 256,
                nullable: false,
                oldClrType: typeof(string),
                oldType: "nvarchar(max)");

            migrationBuilder.AddColumn<int>(
                name: "MergedIntoCustomerId",
                table: "Customers",
                type: "int",
                nullable: true);

            // Leftover policyholder records from before stage 6: no login, nothing waiting for sign-up, and no
            // policies, cars or claims of their own (an account took them over when the policy was added). Each is
            // marked merged into the account with the same email, else the same last name and date of birth.
            // Nothing is deleted. Any left unmatched stay as they are.
            migrationBuilder.Sql("""
                UPDATE c SET MergedIntoCustomerId = target.Id
                FROM Customers c
                CROSS APPLY (
                    SELECT TOP 1 a.Id FROM Customers a
                    WHERE a.Id <> c.Id AND a.AwaitingSignUp = 0 AND a.MergedIntoCustomerId IS NULL
                      AND EXISTS (SELECT 1 FROM AspNetUsers u WHERE u.CustomerId = a.Id)
                      AND (a.Email = c.Email OR (a.LastName = c.LastName AND a.DateOfBirth = c.DateOfBirth))
                    ORDER BY CASE WHEN a.Email = c.Email THEN 0 ELSE 1 END, a.Id) target
                WHERE c.AwaitingSignUp = 0 AND c.MergedIntoCustomerId IS NULL
                  AND NOT EXISTS (SELECT 1 FROM AspNetUsers u WHERE u.CustomerId = c.Id)
                  AND NOT EXISTS (SELECT 1 FROM Policies p WHERE p.CustomerId = c.Id)
                  AND NOT EXISTS (SELECT 1 FROM Vehicles v WHERE v.CustomerId = c.Id)
                  AND NOT EXISTS (SELECT 1 FROM Claims cl WHERE cl.CustomerId = c.Id);
                """);

            migrationBuilder.CreateIndex(
                name: "IX_Customers_Email",
                table: "Customers",
                column: "Email",
                unique: true,
                filter: "[AwaitingSignUp] = 0 AND [MergedIntoCustomerId] IS NULL");

            migrationBuilder.CreateIndex(
                name: "IX_Customers_MergedIntoCustomerId",
                table: "Customers",
                column: "MergedIntoCustomerId");

            migrationBuilder.AddForeignKey(
                name: "FK_Customers_Customers_MergedIntoCustomerId",
                table: "Customers",
                column: "MergedIntoCustomerId",
                principalTable: "Customers",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_Customers_Customers_MergedIntoCustomerId",
                table: "Customers");

            migrationBuilder.DropIndex(
                name: "IX_Customers_Email",
                table: "Customers");

            migrationBuilder.DropIndex(
                name: "IX_Customers_MergedIntoCustomerId",
                table: "Customers");

            migrationBuilder.DropColumn(
                name: "MergedIntoCustomerId",
                table: "Customers");

            migrationBuilder.AlterColumn<string>(
                name: "Email",
                table: "Customers",
                type: "nvarchar(max)",
                nullable: false,
                oldClrType: typeof(string),
                oldType: "nvarchar(256)",
                oldMaxLength: 256);
        }
    }
}
