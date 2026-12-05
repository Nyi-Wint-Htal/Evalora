using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace Evalora.Migrations
{
    /// <inheritdoc />
    public partial class V7SharedPassages : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "PassageId",
                schema: "evalora",
                table: "Questions",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "PassageOrder",
                schema: "evalora",
                table: "Questions",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<int>(
                name: "PassageGroup",
                schema: "evalora",
                table: "AttemptQuestions",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "PassageText",
                schema: "evalora",
                table: "AttemptQuestions",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "PassageTitle",
                schema: "evalora",
                table: "AttemptQuestions",
                type: "text",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "Passages",
                schema: "evalora",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    Title = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    Text = table.Column<string>(type: "text", nullable: false),
                    SubjectId = table.Column<int>(type: "integer", nullable: false),
                    LevelId = table.Column<int>(type: "integer", nullable: false),
                    IsActive = table.Column<bool>(type: "boolean", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Passages", x => x.Id);
                    table.ForeignKey(
                        name: "FK_Passages_Levels_LevelId",
                        column: x => x.LevelId,
                        principalSchema: "evalora",
                        principalTable: "Levels",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_Passages_Subjects_SubjectId",
                        column: x => x.SubjectId,
                        principalSchema: "evalora",
                        principalTable: "Subjects",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_Questions_PassageId_PassageOrder",
                schema: "evalora",
                table: "Questions",
                columns: new[] { "PassageId", "PassageOrder" });

            migrationBuilder.CreateIndex(
                name: "IX_Passages_LevelId",
                schema: "evalora",
                table: "Passages",
                column: "LevelId");

            migrationBuilder.CreateIndex(
                name: "IX_Passages_SubjectId",
                schema: "evalora",
                table: "Passages",
                column: "SubjectId");

            migrationBuilder.AddForeignKey(
                name: "FK_Questions_Passages_PassageId",
                schema: "evalora",
                table: "Questions",
                column: "PassageId",
                principalSchema: "evalora",
                principalTable: "Passages",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_Questions_Passages_PassageId",
                schema: "evalora",
                table: "Questions");

            migrationBuilder.DropTable(
                name: "Passages",
                schema: "evalora");

            migrationBuilder.DropIndex(
                name: "IX_Questions_PassageId_PassageOrder",
                schema: "evalora",
                table: "Questions");

            migrationBuilder.DropColumn(
                name: "PassageId",
                schema: "evalora",
                table: "Questions");

            migrationBuilder.DropColumn(
                name: "PassageOrder",
                schema: "evalora",
                table: "Questions");

            migrationBuilder.DropColumn(
                name: "PassageGroup",
                schema: "evalora",
                table: "AttemptQuestions");

            migrationBuilder.DropColumn(
                name: "PassageText",
                schema: "evalora",
                table: "AttemptQuestions");

            migrationBuilder.DropColumn(
                name: "PassageTitle",
                schema: "evalora",
                table: "AttemptQuestions");
        }
    }
}
