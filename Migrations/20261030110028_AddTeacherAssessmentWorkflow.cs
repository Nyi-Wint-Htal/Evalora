using System;
using Microsoft.EntityFrameworkCore.Migrations;
using MySql.EntityFrameworkCore.Metadata;

#nullable disable

namespace Evalora.Migrations
{
    /// <inheritdoc />
    public partial class AddTeacherAssessmentWorkflow : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_TestAttempts_TestId_NormalizedEmail",
                table: "TestAttempts");

            migrationBuilder.AddColumn<int>(
                name: "TeacherAssessmentId",
                table: "TestAttempts",
                type: "int",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "TeacherAssessments",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("MySQL:ValueGenerationStrategy", MySQLValueGenerationStrategy.IdentityColumn),
                    TestId = table.Column<int>(type: "int", nullable: false),
                    TeacherId = table.Column<string>(type: "varchar(255)", nullable: false),
                    PublicId = table.Column<Guid>(type: "char(36)", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "datetime(6)", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_TeacherAssessments", x => x.Id);
                    table.ForeignKey(
                        name: "FK_TeacherAssessments_AspNetUsers_TeacherId",
                        column: x => x.TeacherId,
                        principalTable: "AspNetUsers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_TeacherAssessments_Tests_TestId",
                        column: x => x.TestId,
                        principalTable: "Tests",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                })
                .Annotation("MySQL:Charset", "utf8mb4");

            migrationBuilder.CreateIndex(
                name: "IX_TestAttempts_TeacherAssessmentId_NormalizedEmail",
                table: "TestAttempts",
                columns: new[] { "TeacherAssessmentId", "NormalizedEmail" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_TeacherAssessments_PublicId",
                table: "TeacherAssessments",
                column: "PublicId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_TeacherAssessments_TeacherId",
                table: "TeacherAssessments",
                column: "TeacherId");

            migrationBuilder.CreateIndex(
                name: "IX_TeacherAssessments_TestId_TeacherId",
                table: "TeacherAssessments",
                columns: new[] { "TestId", "TeacherId" },
                unique: true);

            migrationBuilder.AddForeignKey(
                name: "FK_TestAttempts_TeacherAssessments_TeacherAssessmentId",
                table: "TestAttempts",
                column: "TeacherAssessmentId",
                principalTable: "TeacherAssessments",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_TestAttempts_TeacherAssessments_TeacherAssessmentId",
                table: "TestAttempts");

            migrationBuilder.DropTable(
                name: "TeacherAssessments");

            migrationBuilder.DropIndex(
                name: "IX_TestAttempts_TeacherAssessmentId_NormalizedEmail",
                table: "TestAttempts");

            migrationBuilder.DropColumn(
                name: "TeacherAssessmentId",
                table: "TestAttempts");

            migrationBuilder.CreateIndex(
                name: "IX_TestAttempts_TestId_NormalizedEmail",
                table: "TestAttempts",
                columns: new[] { "TestId", "NormalizedEmail" },
                unique: true);
        }
    }
}
