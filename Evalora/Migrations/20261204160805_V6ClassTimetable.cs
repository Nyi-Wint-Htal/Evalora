using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Evalora.Migrations
{
    /// <inheritdoc />
    public partial class V6ClassTimetable : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "StudentClassId",
                schema: "evalora",
                table: "TeachingSchedules",
                type: "integer",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_TeachingSchedules_StudentClassId",
                schema: "evalora",
                table: "TeachingSchedules",
                column: "StudentClassId");

            migrationBuilder.AddForeignKey(
                name: "FK_TeachingSchedules_StudentClasses_StudentClassId",
                schema: "evalora",
                table: "TeachingSchedules",
                column: "StudentClassId",
                principalSchema: "evalora",
                principalTable: "StudentClasses",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_TeachingSchedules_StudentClasses_StudentClassId",
                schema: "evalora",
                table: "TeachingSchedules");

            migrationBuilder.DropIndex(
                name: "IX_TeachingSchedules_StudentClassId",
                schema: "evalora",
                table: "TeachingSchedules");

            migrationBuilder.DropColumn(
                name: "StudentClassId",
                schema: "evalora",
                table: "TeachingSchedules");
        }
    }
}
