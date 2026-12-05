using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Evalora.Migrations
{
    /// <inheritdoc />
    public partial class V8ArchiveAssessments : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTime>(
                name: "ArchivedAt",
                schema: "evalora",
                table: "Tests",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "IsArchived",
                schema: "evalora",
                table: "Tests",
                type: "boolean",
                nullable: false,
                defaultValue: false);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "ArchivedAt",
                schema: "evalora",
                table: "Tests");

            migrationBuilder.DropColumn(
                name: "IsArchived",
                schema: "evalora",
                table: "Tests");
        }
    }
}
