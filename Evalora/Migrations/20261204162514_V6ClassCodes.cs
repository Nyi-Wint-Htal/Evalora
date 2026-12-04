using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace Evalora.Migrations
{
    /// <inheritdoc />
    public partial class V6ClassCodes : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "StudentClassId",
                schema: "evalora",
                table: "TestAttempts",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "StudentClassId",
                schema: "evalora",
                table: "TeachingSchedules",
                type: "integer",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "StudentClasses",
                schema: "evalora",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    TeacherId = table.Column<string>(type: "text", nullable: false),
                    Name = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    LevelId = table.Column<int>(type: "integer", nullable: true),
                    Code = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    CodeDisplay = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    IsActive = table.Column<bool>(type: "boolean", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    CodeChangedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_StudentClasses", x => x.Id);
                    table.ForeignKey(
                        name: "FK_StudentClasses_AspNetUsers_TeacherId",
                        column: x => x.TeacherId,
                        principalSchema: "evalora",
                        principalTable: "AspNetUsers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_StudentClasses_Levels_LevelId",
                        column: x => x.LevelId,
                        principalSchema: "evalora",
                        principalTable: "Levels",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_TestAttempts_StudentClassId",
                schema: "evalora",
                table: "TestAttempts",
                column: "StudentClassId");

            migrationBuilder.CreateIndex(
                name: "IX_TeachingSchedules_StudentClassId",
                schema: "evalora",
                table: "TeachingSchedules",
                column: "StudentClassId");

            migrationBuilder.CreateIndex(
                name: "IX_StudentClasses_LevelId",
                schema: "evalora",
                table: "StudentClasses",
                column: "LevelId");

            migrationBuilder.CreateIndex(
                name: "IX_StudentClasses_TeacherId_Code",
                schema: "evalora",
                table: "StudentClasses",
                columns: new[] { "TeacherId", "Code" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_StudentClasses_TeacherId_Name",
                schema: "evalora",
                table: "StudentClasses",
                columns: new[] { "TeacherId", "Name" },
                unique: true);

            migrationBuilder.AddForeignKey(
                name: "FK_TeachingSchedules_StudentClasses_StudentClassId",
                schema: "evalora",
                table: "TeachingSchedules",
                column: "StudentClassId",
                principalSchema: "evalora",
                principalTable: "StudentClasses",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_TestAttempts_StudentClasses_StudentClassId",
                schema: "evalora",
                table: "TestAttempts",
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

            migrationBuilder.DropForeignKey(
                name: "FK_TestAttempts_StudentClasses_StudentClassId",
                schema: "evalora",
                table: "TestAttempts");

            migrationBuilder.DropTable(
                name: "StudentClasses",
                schema: "evalora");

            migrationBuilder.DropIndex(
                name: "IX_TestAttempts_StudentClassId",
                schema: "evalora",
                table: "TestAttempts");

            migrationBuilder.DropIndex(
                name: "IX_TeachingSchedules_StudentClassId",
                schema: "evalora",
                table: "TeachingSchedules");

            migrationBuilder.DropColumn(
                name: "StudentClassId",
                schema: "evalora",
                table: "TestAttempts");

            migrationBuilder.DropColumn(
                name: "StudentClassId",
                schema: "evalora",
                table: "TeachingSchedules");
        }
    }
}
