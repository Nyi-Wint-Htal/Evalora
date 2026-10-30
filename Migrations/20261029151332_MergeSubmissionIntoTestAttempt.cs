using System;
using Microsoft.EntityFrameworkCore.Migrations;
using MySql.EntityFrameworkCore.Metadata;

#nullable disable

namespace Evalora.Migrations
{
    /// <inheritdoc />
    public partial class MergeSubmissionIntoTestAttempt : Migration
    {
        /// <inheritdoc />
       protected override void Up(MigrationBuilder migrationBuilder)
{
    // 1. Add the result and consent columns to TestAttempts.
    migrationBuilder.AddColumn<DateTime>(
        name: "ConsentUpdatedAt",
        table: "TestAttempts",
        type: "datetime(6)",
        nullable: true);

    migrationBuilder.AddColumn<decimal>(
        name: "MaxScore",
        table: "TestAttempts",
        type: "decimal(8,2)",
        precision: 8,
        scale: 2,
        nullable: true);

    migrationBuilder.AddColumn<decimal>(
        name: "Score",
        table: "TestAttempts",
        type: "decimal(8,2)",
        precision: 8,
        scale: 2,
        nullable: true);

    migrationBuilder.AddColumn<bool>(
        name: "ScoreSharingConsent",
        table: "TestAttempts",
        type: "tinyint(1)",
        nullable: false,
        defaultValue: false);

    migrationBuilder.AddColumn<DateTime>(
        name: "SubmittedAt",
        table: "TestAttempts",
        type: "datetime(6)",
        nullable: true);


    // 2. Copy existing submission results into TestAttempts.
    // IMPORTANT: This must run before the Submissions table is dropped.
    migrationBuilder.Sql(
        """
        UPDATE `TestAttempts` AS ta
        INNER JOIN `Submissions` AS s
            ON s.`TestAttemptId` = ta.`Id`
        SET
            ta.`SubmittedAt` = s.`SubmittedAt`,
            ta.`Score` = s.`Score`,
            ta.`MaxScore` = s.`MaxScore`,
            ta.`ScoreSharingConsent` = s.`ScoreSharingConsent`,
            ta.`ConsentUpdatedAt` = s.`ConsentUpdatedAt`;
        """);


// 3. Remove both foreign keys before changing the indexes.
    migrationBuilder.DropForeignKey(
        name: "FK_SubmissionAnswers_Submissions_SubmissionId_TestAttemptId",
        table: "SubmissionAnswers");

// This foreign key uses the composite index we need to replace.
// Confirm the exact constraint name using SHOW CREATE TABLE
// SubmissionAnswers if MySQL reports that the name does not exist.
    migrationBuilder.DropForeignKey(
        name: "FK_SubmissionAnswers_AttemptQuestions_TestAttemptId_AttemptQues~",
        table: "SubmissionAnswers");
    
    // 4. Remove the old indexes.
    
    migrationBuilder.DropIndex(
        name: "IX_SubmissionAnswers_SubmissionId_AttemptQuestionId",
        table: "SubmissionAnswers");

    migrationBuilder.DropIndex(
        name: "IX_SubmissionAnswers_SubmissionId_TestAttemptId",
        table: "SubmissionAnswers");

    migrationBuilder.DropIndex(
        name: "IX_SubmissionAnswers_TestAttemptId_AttemptQuestionId",
        table: "SubmissionAnswers");


    // 5. Remove SubmissionId from SubmissionAnswers.
    migrationBuilder.DropColumn(
        name: "SubmissionId",
        table: "SubmissionAnswers");


    // 6. Remove Submissions only after its result data has been copied.
    migrationBuilder.DropTable(
        name: "Submissions");


    // 7. Add the new unique index for attempts.
    migrationBuilder.CreateIndex(
        name: "IX_TestAttempts_TestId_NormalizedEmail",
        table: "TestAttempts",
        columns: new[] { "TestId", "NormalizedEmail" },
        unique: true);


    // 8. Recreate the answer index.
    migrationBuilder.CreateIndex(
        name: "IX_SubmissionAnswers_TestAttemptId_AttemptQuestionId",
        table: "SubmissionAnswers",
        columns: new[] { "TestAttemptId", "AttemptQuestionId" },
        unique: true);
    
    migrationBuilder.AddForeignKey(
        name: "FK_SubmissionAnswers_AttemptQuestions_TestAttemptId_AttemptQues~",
        table: "SubmissionAnswers",
        columns: new[] { "TestAttemptId", "AttemptQuestionId" },
        principalTable: "AttemptQuestions",
        principalColumns: new[] { "TestAttemptId", "Id" },
        onDelete: ReferentialAction.Restrict);


    // 9. Configure SubmissionAnswers to reference TestAttempts directly.
    migrationBuilder.AddForeignKey(
        name: "FK_SubmissionAnswers_TestAttempts_TestAttemptId",
        table: "SubmissionAnswers",
        column: "TestAttemptId",
        principalTable: "TestAttempts",
        principalColumn: "Id",
        onDelete: ReferentialAction.Restrict);
}
        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_SubmissionAnswers_TestAttempts_TestAttemptId",
                table: "SubmissionAnswers");

            migrationBuilder.DropIndex(
                name: "IX_TestAttempts_TestId_NormalizedEmail",
                table: "TestAttempts");
            
            migrationBuilder.DropForeignKey(
                name: "FK_SubmissionAnswers_AttemptQuestions_TestAttemptId_AttemptQues~",
                table: "SubmissionAnswers");
            
            migrationBuilder.DropIndex(
                name: "IX_SubmissionAnswers_TestAttemptId_AttemptQuestionId",
                table: "SubmissionAnswers");

            migrationBuilder.DropColumn(
                name: "ConsentUpdatedAt",
                table: "TestAttempts");

            migrationBuilder.DropColumn(
                name: "MaxScore",
                table: "TestAttempts");

            migrationBuilder.DropColumn(
                name: "Score",
                table: "TestAttempts");

            migrationBuilder.DropColumn(
                name: "ScoreSharingConsent",
                table: "TestAttempts");

            migrationBuilder.DropColumn(
                name: "SubmittedAt",
                table: "TestAttempts");

            migrationBuilder.AddColumn<int>(
                name: "SubmissionId",
                table: "SubmissionAnswers",
                type: "int",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.CreateTable(
                name: "Submissions",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("MySQL:ValueGenerationStrategy", MySQLValueGenerationStrategy.IdentityColumn),
                    TestId = table.Column<int>(type: "int", nullable: false),
                    TestVersionId = table.Column<int>(type: "int", nullable: false),
                    TestAttemptId = table.Column<int>(type: "int", nullable: false),
                    ConsentUpdatedAt = table.Column<DateTime>(type: "datetime(6)", nullable: true),
                    MaxScore = table.Column<decimal>(type: "decimal(8,2)", precision: 8, scale: 2, nullable: false),
                    NormalizedEmail = table.Column<string>(type: "varchar(255)", nullable: false),
                    Score = table.Column<decimal>(type: "decimal(8,2)", precision: 8, scale: 2, nullable: false),
                    ScoreSharingConsent = table.Column<bool>(type: "tinyint(1)", nullable: false),
                    StudentEmail = table.Column<string>(type: "longtext", nullable: false),
                    StudentName = table.Column<string>(type: "longtext", nullable: false),
                    SubmittedAt = table.Column<DateTime>(type: "datetime(6)", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Submissions", x => x.Id);
                    table.UniqueConstraint("AK_Submissions_Id_TestAttemptId", x => new { x.Id, x.TestAttemptId });
                    table.UniqueConstraint("AK_Submissions_Id_TestVersionId", x => new { x.Id, x.TestVersionId });
                    table.ForeignKey(
                        name: "FK_Submissions_TestAttempts_TestId_TestVersionId_TestAttemptId",
                        columns: x => new { x.TestId, x.TestVersionId, x.TestAttemptId },
                        principalTable: "TestAttempts",
                        principalColumns: new[] { "TestId", "TestVersionId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_Submissions_TestVersions_TestId_TestVersionId",
                        columns: x => new { x.TestId, x.TestVersionId },
                        principalTable: "TestVersions",
                        principalColumns: new[] { "TestId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_Submissions_Tests_TestId",
                        column: x => x.TestId,
                        principalTable: "Tests",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                })
                .Annotation("MySQL:Charset", "utf8mb4");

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
                name: "IX_Submissions_TestAttemptId",
                table: "Submissions",
                column: "TestAttemptId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Submissions_TestId_NormalizedEmail",
                table: "Submissions",
                columns: new[] { "TestId", "NormalizedEmail" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Submissions_TestId_TestVersionId_TestAttemptId",
                table: "Submissions",
                columns: new[] { "TestId", "TestVersionId", "TestAttemptId" },
                unique: true);

            migrationBuilder.AddForeignKey(
                name: "FK_SubmissionAnswers_Submissions_SubmissionId_TestAttemptId",
                table: "SubmissionAnswers",
                columns: new[] { "SubmissionId", "TestAttemptId" },
                principalTable: "Submissions",
                principalColumns: new[] { "Id", "TestAttemptId" },
                onDelete: ReferentialAction.Restrict);
        }
    }
}
