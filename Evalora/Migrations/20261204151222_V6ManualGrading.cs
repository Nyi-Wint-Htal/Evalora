using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Evalora.Migrations
{
    /// <inheritdoc />
    public partial class V6ManualGrading : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<decimal>(
                name: "AutoAwardedMarks",
                schema: "evalora",
                table: "SubmissionAnswers",
                type: "numeric(8,2)",
                precision: 8,
                scale: 2,
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<bool>(
                name: "AutoIsCorrect",
                schema: "evalora",
                table: "SubmissionAnswers",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            // Existing submissions were graded automatically: record that grade
            // as the automatic one. Only the two new columns are written.
            migrationBuilder.Sql(
                "UPDATE evalora.\"SubmissionAnswers\" " +
                "SET \"AutoIsCorrect\" = \"IsCorrect\", \"AutoAwardedMarks\" = \"AwardedMarks\";");

            migrationBuilder.AddColumn<decimal>(
                name: "ManualAwardedMarks",
                schema: "evalora",
                table: "SubmissionAnswers",
                type: "numeric(8,2)",
                precision: 8,
                scale: 2,
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "ManualIsCorrect",
                schema: "evalora",
                table: "SubmissionAnswers",
                type: "boolean",
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "ManuallyGradedAt",
                schema: "evalora",
                table: "SubmissionAnswers",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ManuallyGradedById",
                schema: "evalora",
                table: "SubmissionAnswers",
                type: "text",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_SubmissionAnswers_ManuallyGradedById",
                schema: "evalora",
                table: "SubmissionAnswers",
                column: "ManuallyGradedById");

            migrationBuilder.AddCheckConstraint(
                name: "CK_SubmissionAnswers_ManualAwardedMarks_NonNegative",
                schema: "evalora",
                table: "SubmissionAnswers",
                sql: "\"ManualAwardedMarks\" IS NULL OR \"ManualAwardedMarks\" >= 0");

            migrationBuilder.AddCheckConstraint(
                name: "CK_SubmissionAnswers_ManualGrade_Pair",
                schema: "evalora",
                table: "SubmissionAnswers",
                sql: "(\"ManualIsCorrect\" IS NULL) = (\"ManualAwardedMarks\" IS NULL)");

            migrationBuilder.AddForeignKey(
                name: "FK_SubmissionAnswers_AspNetUsers_ManuallyGradedById",
                schema: "evalora",
                table: "SubmissionAnswers",
                column: "ManuallyGradedById",
                principalSchema: "evalora",
                principalTable: "AspNetUsers",
                principalColumn: "Id",
                onDelete: ReferentialAction.SetNull);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_SubmissionAnswers_AspNetUsers_ManuallyGradedById",
                schema: "evalora",
                table: "SubmissionAnswers");

            migrationBuilder.DropIndex(
                name: "IX_SubmissionAnswers_ManuallyGradedById",
                schema: "evalora",
                table: "SubmissionAnswers");

            migrationBuilder.DropCheckConstraint(
                name: "CK_SubmissionAnswers_ManualAwardedMarks_NonNegative",
                schema: "evalora",
                table: "SubmissionAnswers");

            migrationBuilder.DropCheckConstraint(
                name: "CK_SubmissionAnswers_ManualGrade_Pair",
                schema: "evalora",
                table: "SubmissionAnswers");

            migrationBuilder.DropColumn(
                name: "AutoAwardedMarks",
                schema: "evalora",
                table: "SubmissionAnswers");

            migrationBuilder.DropColumn(
                name: "AutoIsCorrect",
                schema: "evalora",
                table: "SubmissionAnswers");

            migrationBuilder.DropColumn(
                name: "ManualAwardedMarks",
                schema: "evalora",
                table: "SubmissionAnswers");

            migrationBuilder.DropColumn(
                name: "ManualIsCorrect",
                schema: "evalora",
                table: "SubmissionAnswers");

            migrationBuilder.DropColumn(
                name: "ManuallyGradedAt",
                schema: "evalora",
                table: "SubmissionAnswers");

            migrationBuilder.DropColumn(
                name: "ManuallyGradedById",
                schema: "evalora",
                table: "SubmissionAnswers");
        }
    }
}
