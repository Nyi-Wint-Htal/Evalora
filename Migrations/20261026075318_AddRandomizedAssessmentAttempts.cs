using System;
using Microsoft.EntityFrameworkCore.Migrations;
using MySql.EntityFrameworkCore.Metadata;

#nullable disable

namespace Evalora.Migrations
{
    /// <inheritdoc />
    public partial class AddRandomizedAssessmentAttempts : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // Remove old foreign keys before dropping their supporting indexes.

            migrationBuilder.DropForeignKey(
                name: "FK_Submissions_TestVersions_TestId_TestVersionId",
                table: "Submissions");

            migrationBuilder.DropForeignKey(
                name: "FK_SubmissionAnswers_Submissions_SubmissionId_TestVersionId",
                table: "SubmissionAnswers");

            migrationBuilder.DropForeignKey(
                name: "FK_SubmissionAnswers_TestVersionQuestions_TestVersionId_TestVer~",
                table: "SubmissionAnswers");

            // Keep the remaining original migration operations below.
            migrationBuilder.DropIndex(
                name: "IX_Submissions_TestId_TestVersionId",
                table: "Submissions");

            migrationBuilder.DropIndex(
                name: "IX_SubmissionAnswers_SubmissionId_TestVersionId",
                table: "SubmissionAnswers");

            migrationBuilder.DropIndex(
                name: "IX_SubmissionAnswers_SubmissionId_TestVersionQuestionId",
                table: "SubmissionAnswers");

            migrationBuilder.DropIndex(
                name: "IX_SubmissionAnswers_TestVersionId_TestVersionQuestionId",
                table: "SubmissionAnswers");

            migrationBuilder.DropColumn(
                name: "TestVersionQuestionId",
                table: "SubmissionAnswers");

            migrationBuilder.DropColumn(
                name: "TestVersionId",
                table: "SubmissionAnswers");

            migrationBuilder.AddColumn<int>(
                name: "TestAttemptId",
                table: "SubmissionAnswers",
                type: "int",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<int>(
                name: "AttemptQuestionId",
                table: "SubmissionAnswers",
                type: "int",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<int>(
                name: "TestAttemptId",
                table: "Submissions",
                type: "int",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddUniqueConstraint(
                name: "AK_Submissions_Id_TestAttemptId",
                table: "Submissions",
                columns: new[] { "Id", "TestAttemptId" });

            migrationBuilder.CreateTable(
                name: "TestAttempts",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("MySQL:ValueGenerationStrategy", MySQLValueGenerationStrategy.IdentityColumn),
                    TestId = table.Column<int>(type: "int", nullable: false),
                    TestVersionId = table.Column<int>(type: "int", nullable: false),
                    StudentName = table.Column<string>(type: "longtext", nullable: false),
                    StudentEmail = table.Column<string>(type: "longtext", nullable: false),
                    NormalizedEmail = table.Column<string>(type: "varchar(255)", nullable: false),
                    StartedAt = table.Column<DateTime>(type: "datetime(6)", nullable: false),
                    CompletedAt = table.Column<DateTime>(type: "datetime(6)", nullable: true),
                    IsCompleted = table.Column<bool>(type: "tinyint(1)", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_TestAttempts", x => x.Id);
                    table.UniqueConstraint("AK_TestAttempts_TestId_TestVersionId_Id", x => new { x.TestId, x.TestVersionId, x.Id });
                    table.ForeignKey(
                        name: "FK_TestAttempts_TestVersions_TestId_TestVersionId",
                        columns: x => new { x.TestId, x.TestVersionId },
                        principalTable: "TestVersions",
                        principalColumns: new[] { "TestId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_TestAttempts_Tests_TestId",
                        column: x => x.TestId,
                        principalTable: "Tests",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                })
                .Annotation("MySQL:Charset", "utf8mb4");

            migrationBuilder.CreateTable(
                name: "TestFormatRules",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("MySQL:ValueGenerationStrategy", MySQLValueGenerationStrategy.IdentityColumn),
                    TestId = table.Column<int>(type: "int", nullable: false),
                    TestVersionId = table.Column<int>(type: "int", nullable: false),
                    QuestionType = table.Column<string>(type: "varchar(255)", nullable: false),
                    QuestionCount = table.Column<int>(type: "int", nullable: false),
                    MarksPerQuestion = table.Column<decimal>(type: "decimal(8,2)", precision: 8, scale: 2, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_TestFormatRules", x => x.Id);
                    table.ForeignKey(
                        name: "FK_TestFormatRules_TestVersions_TestId_TestVersionId",
                        columns: x => new { x.TestId, x.TestVersionId },
                        principalTable: "TestVersions",
                        principalColumns: new[] { "TestId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                })
                .Annotation("MySQL:Charset", "utf8mb4");

            migrationBuilder.CreateTable(
                name: "AttemptQuestions",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("MySQL:ValueGenerationStrategy", MySQLValueGenerationStrategy.IdentityColumn),
                    TestAttemptId = table.Column<int>(type: "int", nullable: false),
                    SourceQuestionId = table.Column<int>(type: "int", nullable: true),
                    QuestionText = table.Column<string>(type: "longtext", nullable: false),
                    QuestionType = table.Column<string>(type: "longtext", nullable: false),
                    QuestionDataJson = table.Column<string>(type: "longtext", nullable: true),
                    AnswerKeyJson = table.Column<string>(type: "longtext", nullable: true),
                    SortOrder = table.Column<int>(type: "int", nullable: false),
                    Marks = table.Column<decimal>(type: "decimal(8,2)", precision: 8, scale: 2, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AttemptQuestions", x => x.Id);
                    table.UniqueConstraint("AK_AttemptQuestions_TestAttemptId_Id", x => new { x.TestAttemptId, x.Id });
                    table.ForeignKey(
                        name: "FK_AttemptQuestions_TestAttempts_TestAttemptId",
                        column: x => x.TestAttemptId,
                        principalTable: "TestAttempts",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                })
                .Annotation("MySQL:Charset", "utf8mb4");

            migrationBuilder.CreateIndex(
                name: "IX_Submissions_TestAttemptId",
                table: "Submissions",
                column: "TestAttemptId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Submissions_TestId_TestVersionId_TestAttemptId",
                table: "Submissions",
                columns: new[] { "TestId", "TestVersionId", "TestAttemptId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_SubmissionAnswers_SubmissionId_AttemptQuestionId",
                table: "SubmissionAnswers",
                columns: new[] { "SubmissionId", "AttemptQuestionId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_SubmissionAnswers_SubmissionId_TestAttemptId",
                table: "SubmissionAnswers",
                columns: new[] { "SubmissionId", "TestAttemptId" });

            migrationBuilder.CreateIndex(
                name: "IX_SubmissionAnswers_TestAttemptId_AttemptQuestionId",
                table: "SubmissionAnswers",
                columns: new[] { "TestAttemptId", "AttemptQuestionId" });

            migrationBuilder.CreateIndex(
                name: "IX_AttemptQuestions_TestAttemptId_SortOrder",
                table: "AttemptQuestions",
                columns: new[] { "TestAttemptId", "SortOrder" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_TestAttempts_TestId_NormalizedEmail_IsCompleted",
                table: "TestAttempts",
                columns: new[] { "TestId", "NormalizedEmail", "IsCompleted" });

            migrationBuilder.CreateIndex(
                name: "IX_TestFormatRules_TestId_TestVersionId",
                table: "TestFormatRules",
                columns: new[] { "TestId", "TestVersionId" });

            migrationBuilder.CreateIndex(
                name: "IX_TestFormatRules_TestVersionId_QuestionType",
                table: "TestFormatRules",
                columns: new[] { "TestVersionId", "QuestionType" },
                unique: true);

            migrationBuilder.AddForeignKey(
                name: "FK_SubmissionAnswers_AttemptQuestions_TestAttemptId_AttemptQues~",
                table: "SubmissionAnswers",
                columns: new[] { "TestAttemptId", "AttemptQuestionId" },
                principalTable: "AttemptQuestions",
                principalColumns: new[] { "TestAttemptId", "Id" },
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_SubmissionAnswers_Submissions_SubmissionId_TestAttemptId",
                table: "SubmissionAnswers",
                columns: new[] { "SubmissionId", "TestAttemptId" },
                principalTable: "Submissions",
                principalColumns: new[] { "Id", "TestAttemptId" },
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_Submissions_TestAttempts_TestId_TestVersionId_TestAttemptId",
                table: "Submissions",
                columns: new[] { "TestId", "TestVersionId", "TestAttemptId" },
                principalTable: "TestAttempts",
                principalColumns: new[] { "TestId", "TestVersionId", "Id" },
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "AttemptQuestions");

            migrationBuilder.DropTable(
                name: "TestFormatRules");

            migrationBuilder.DropTable(
                name: "TestAttempts");

            migrationBuilder.DropUniqueConstraint(
                name: "AK_Submissions_Id_TestAttemptId",
                table: "Submissions");

            migrationBuilder.DropIndex(
                name: "IX_Submissions_TestAttemptId",
                table: "Submissions");

            migrationBuilder.DropIndex(
                name: "IX_Submissions_TestId_TestVersionId_TestAttemptId",
                table: "Submissions");

            migrationBuilder.DropIndex(
                name: "IX_SubmissionAnswers_SubmissionId_AttemptQuestionId",
                table: "SubmissionAnswers");

            migrationBuilder.DropIndex(
                name: "IX_SubmissionAnswers_SubmissionId_TestAttemptId",
                table: "SubmissionAnswers");

            migrationBuilder.DropIndex(
                name: "IX_SubmissionAnswers_TestAttemptId_AttemptQuestionId",
                table: "SubmissionAnswers");

            migrationBuilder.DropColumn(
                name: "TestAttemptId",
                table: "Submissions");

            migrationBuilder.DropColumn(
                name: "TestAttemptId",
                table: "SubmissionAnswers");

            migrationBuilder.DropColumn(
                name: "AttemptQuestionId",
                table: "SubmissionAnswers");

            migrationBuilder.AddColumn<int>(
                name: "TestVersionId",
                table: "SubmissionAnswers",
                type: "int",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<int>(
                name: "TestVersionQuestionId",
                table: "SubmissionAnswers",
                type: "int",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.CreateIndex(
                name: "IX_Submissions_TestId_TestVersionId",
                table: "Submissions",
                columns: new[] { "TestId", "TestVersionId" });

            migrationBuilder.CreateIndex(
                name: "IX_SubmissionAnswers_SubmissionId_TestVersionId",
                table: "SubmissionAnswers",
                columns: new[] { "SubmissionId", "TestVersionId" });

            migrationBuilder.CreateIndex(
                name: "IX_SubmissionAnswers_SubmissionId_TestVersionQuestionId",
                table: "SubmissionAnswers",
                columns: new[] { "SubmissionId", "TestVersionQuestionId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_SubmissionAnswers_TestVersionId_TestVersionQuestionId",
                table: "SubmissionAnswers",
                columns: new[] { "TestVersionId", "TestVersionQuestionId" });

            migrationBuilder.AddForeignKey(
                name: "FK_SubmissionAnswers_Submissions_SubmissionId_TestVersionId",
                table: "SubmissionAnswers",
                columns: new[] { "SubmissionId", "TestVersionId" },
                principalTable: "Submissions",
                principalColumns: new[] { "Id", "TestVersionId" },
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_SubmissionAnswers_TestVersionQuestions_TestVersionId_TestVer~",
                table: "SubmissionAnswers",
                columns: new[] { "TestVersionId", "TestVersionQuestionId" },
                principalTable: "TestVersionQuestions",
                principalColumns: new[] { "TestVersionId", "Id" },
                onDelete: ReferentialAction.Restrict);
        }
    }
}
