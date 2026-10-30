using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Evalora.Migrations
{
    /// <inheritdoc />
    public partial class RemoveObsoleteAttemptIndex : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_TestAttempts_TestId_NormalizedEmail_IsCompleted",
                table: "TestAttempts");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateIndex(
                name: "IX_TestAttempts_TestId_NormalizedEmail_IsCompleted",
                table: "TestAttempts",
                columns: new[] { "TestId", "NormalizedEmail", "IsCompleted" });
        }
    }
}
