using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace Evalora.Data.Migrations
{
    /// <inheritdoc />
    public partial class V4AccountsAdminsTeaching : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "NotifyAccountEmails",
                schema: "evalora",
                table: "AspNetUsers",
                type: "boolean",
                nullable: false,
                defaultValue: true);

            migrationBuilder.AddColumn<bool>(
                name: "NotifyAssessmentEmails",
                schema: "evalora",
                table: "AspNetUsers",
                type: "boolean",
                nullable: false,
                defaultValue: true);

            migrationBuilder.AddColumn<string>(
                name: "PendingEmail",
                schema: "evalora",
                table: "AspNetUsers",
                type: "character varying(256)",
                maxLength: 256,
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "PendingEmailRequestedAt",
                schema: "evalora",
                table: "AspNetUsers",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ThemePreference",
                schema: "evalora",
                table: "AspNetUsers",
                type: "character varying(10)",
                maxLength: 10,
                nullable: false,
                defaultValue: "system");

            migrationBuilder.CreateTable(
                name: "AccountInvitations",
                schema: "evalora",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    Kind = table.Column<int>(type: "integer", nullable: false),
                    Role = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    Email = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: false),
                    NormalizedEmail = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: false),
                    FullName = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    UserId = table.Column<string>(type: "text", nullable: true),
                    TokenHash = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    ExpiresAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    AcceptedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    RevokedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    CreatedById = table.Column<string>(type: "text", nullable: false),
                    DeliveredByEmail = table.Column<bool>(type: "boolean", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AccountInvitations", x => x.Id);
                    table.ForeignKey(
                        name: "FK_AccountInvitations_AspNetUsers_CreatedById",
                        column: x => x.CreatedById,
                        principalSchema: "evalora",
                        principalTable: "AspNetUsers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_AccountInvitations_AspNetUsers_UserId",
                        column: x => x.UserId,
                        principalSchema: "evalora",
                        principalTable: "AspNetUsers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "AdminActivities",
                schema: "evalora",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    ActorId = table.Column<string>(type: "text", nullable: false),
                    Action = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    TargetType = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: true),
                    TargetId = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    Summary = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AdminActivities", x => x.Id);
                    table.ForeignKey(
                        name: "FK_AdminActivities_AspNetUsers_ActorId",
                        column: x => x.ActorId,
                        principalSchema: "evalora",
                        principalTable: "AspNetUsers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "SchoolClosures",
                schema: "evalora",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    Date = table.Column<DateOnly>(type: "date", nullable: false),
                    Name = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    CreatedById = table.Column<string>(type: "character varying(450)", maxLength: 450, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_SchoolClosures", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "SystemSettings",
                schema: "evalora",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false),
                    SchoolTimeZone = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    InvitationValidityDays = table.Column<int>(type: "integer", nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    UpdatedById = table.Column<string>(type: "character varying(450)", maxLength: 450, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_SystemSettings", x => x.Id);
                    table.CheckConstraint("CK_SystemSettings_Singleton", "\"Id\" = 1");
                });

            migrationBuilder.CreateTable(
                name: "TeachingSchedules",
                schema: "evalora",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    TeacherId = table.Column<string>(type: "text", nullable: false),
                    DayOfWeek = table.Column<int>(type: "integer", nullable: false),
                    StartTime = table.Column<TimeOnly>(type: "time without time zone", nullable: false),
                    EndTime = table.Column<TimeOnly>(type: "time without time zone", nullable: false),
                    Label = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    Notes = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    EffectiveFrom = table.Column<DateOnly>(type: "date", nullable: false),
                    EffectiveTo = table.Column<DateOnly>(type: "date", nullable: true),
                    ReplacesScheduleId = table.Column<int>(type: "integer", nullable: true),
                    CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    CreatedById = table.Column<string>(type: "character varying(450)", maxLength: 450, nullable: false),
                    EndedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_TeachingSchedules", x => x.Id);
                    table.CheckConstraint("CK_TeachingSchedules_Times", "\"EndTime\" > \"StartTime\"");
                    table.ForeignKey(
                        name: "FK_TeachingSchedules_AspNetUsers_TeacherId",
                        column: x => x.TeacherId,
                        principalSchema: "evalora",
                        principalTable: "AspNetUsers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_TeachingSchedules_TeachingSchedules_ReplacesScheduleId",
                        column: x => x.ReplacesScheduleId,
                        principalSchema: "evalora",
                        principalTable: "TeachingSchedules",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "UserSessions",
                schema: "evalora",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    UserId = table.Column<string>(type: "text", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    LastSeenAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    IpAddress = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    UserAgent = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: true),
                    IsPersistent = table.Column<bool>(type: "boolean", nullable: false),
                    RevokedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    RevokedReason = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_UserSessions", x => x.Id);
                    table.ForeignKey(
                        name: "FK_UserSessions_AspNetUsers_UserId",
                        column: x => x.UserId,
                        principalSchema: "evalora",
                        principalTable: "AspNetUsers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "ClassSessions",
                schema: "evalora",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    TeacherId = table.Column<string>(type: "text", nullable: false),
                    Date = table.Column<DateOnly>(type: "date", nullable: false),
                    StartTime = table.Column<TimeOnly>(type: "time without time zone", nullable: false),
                    EndTime = table.Column<TimeOnly>(type: "time without time zone", nullable: false),
                    Label = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    Notes = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    Origin = table.Column<int>(type: "integer", nullable: false),
                    ScheduleId = table.Column<int>(type: "integer", nullable: true),
                    RescheduledFromId = table.Column<int>(type: "integer", nullable: true),
                    Status = table.Column<int>(type: "integer", nullable: false),
                    StatusNote = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    StatusChangedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    StatusChangedById = table.Column<string>(type: "character varying(450)", maxLength: 450, nullable: true),
                    ClosureId = table.Column<int>(type: "integer", nullable: true),
                    CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    CreatedById = table.Column<string>(type: "character varying(450)", maxLength: 450, nullable: true),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ClassSessions", x => x.Id);
                    table.CheckConstraint("CK_ClassSessions_Times", "\"EndTime\" > \"StartTime\"");
                    table.ForeignKey(
                        name: "FK_ClassSessions_AspNetUsers_TeacherId",
                        column: x => x.TeacherId,
                        principalSchema: "evalora",
                        principalTable: "AspNetUsers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_ClassSessions_ClassSessions_RescheduledFromId",
                        column: x => x.RescheduledFromId,
                        principalSchema: "evalora",
                        principalTable: "ClassSessions",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_ClassSessions_SchoolClosures_ClosureId",
                        column: x => x.ClosureId,
                        principalSchema: "evalora",
                        principalTable: "SchoolClosures",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.SetNull);
                    table.ForeignKey(
                        name: "FK_ClassSessions_TeachingSchedules_ScheduleId",
                        column: x => x.ScheduleId,
                        principalSchema: "evalora",
                        principalTable: "TeachingSchedules",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "AttendanceAudits",
                schema: "evalora",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    ClassSessionId = table.Column<int>(type: "integer", nullable: false),
                    FromStatus = table.Column<int>(type: "integer", nullable: false),
                    ToStatus = table.Column<int>(type: "integer", nullable: false),
                    ChangedById = table.Column<string>(type: "text", nullable: false),
                    ChangedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    Note = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AttendanceAudits", x => x.Id);
                    table.ForeignKey(
                        name: "FK_AttendanceAudits_AspNetUsers_ChangedById",
                        column: x => x.ChangedById,
                        principalSchema: "evalora",
                        principalTable: "AspNetUsers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_AttendanceAudits_ClassSessions_ClassSessionId",
                        column: x => x.ClassSessionId,
                        principalSchema: "evalora",
                        principalTable: "ClassSessions",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.InsertData(
                schema: "evalora",
                table: "SystemSettings",
                columns: new[] { "Id", "InvitationValidityDays", "SchoolTimeZone", "UpdatedAt", "UpdatedById" },
                values: new object[] { 1, 7, "Asia/Bangkok", null, null });

            migrationBuilder.CreateIndex(
                name: "IX_AccountInvitations_CreatedById",
                schema: "evalora",
                table: "AccountInvitations",
                column: "CreatedById");

            migrationBuilder.CreateIndex(
                name: "IX_AccountInvitations_OpenPerEmail",
                schema: "evalora",
                table: "AccountInvitations",
                column: "NormalizedEmail",
                unique: true,
                filter: "\"AcceptedAt\" IS NULL AND \"RevokedAt\" IS NULL");

            migrationBuilder.CreateIndex(
                name: "IX_AccountInvitations_TokenHash",
                schema: "evalora",
                table: "AccountInvitations",
                column: "TokenHash",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_AccountInvitations_UserId",
                schema: "evalora",
                table: "AccountInvitations",
                column: "UserId");

            migrationBuilder.CreateIndex(
                name: "IX_AdminActivities_ActorId",
                schema: "evalora",
                table: "AdminActivities",
                column: "ActorId");

            migrationBuilder.CreateIndex(
                name: "IX_AdminActivities_CreatedAt",
                schema: "evalora",
                table: "AdminActivities",
                column: "CreatedAt");

            migrationBuilder.CreateIndex(
                name: "IX_AttendanceAudits_ChangedById",
                schema: "evalora",
                table: "AttendanceAudits",
                column: "ChangedById");

            migrationBuilder.CreateIndex(
                name: "IX_AttendanceAudits_ClassSessionId_ChangedAt",
                schema: "evalora",
                table: "AttendanceAudits",
                columns: new[] { "ClassSessionId", "ChangedAt" });

            migrationBuilder.CreateIndex(
                name: "IX_ClassSessions_ClosureId",
                schema: "evalora",
                table: "ClassSessions",
                column: "ClosureId");

            migrationBuilder.CreateIndex(
                name: "IX_ClassSessions_Date",
                schema: "evalora",
                table: "ClassSessions",
                column: "Date");

            migrationBuilder.CreateIndex(
                name: "IX_ClassSessions_RescheduledFromId",
                schema: "evalora",
                table: "ClassSessions",
                column: "RescheduledFromId",
                unique: true,
                filter: "\"RescheduledFromId\" IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_ClassSessions_Schedule_Date",
                schema: "evalora",
                table: "ClassSessions",
                columns: new[] { "ScheduleId", "Date" },
                unique: true,
                filter: "\"ScheduleId\" IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_ClassSessions_TeacherId_Date",
                schema: "evalora",
                table: "ClassSessions",
                columns: new[] { "TeacherId", "Date" });

            migrationBuilder.CreateIndex(
                name: "IX_SchoolClosures_Date",
                schema: "evalora",
                table: "SchoolClosures",
                column: "Date",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_TeachingSchedules_ReplacesScheduleId",
                schema: "evalora",
                table: "TeachingSchedules",
                column: "ReplacesScheduleId");

            migrationBuilder.CreateIndex(
                name: "IX_TeachingSchedules_TeacherId_DayOfWeek",
                schema: "evalora",
                table: "TeachingSchedules",
                columns: new[] { "TeacherId", "DayOfWeek" });

            migrationBuilder.CreateIndex(
                name: "IX_UserSessions_UserId_RevokedAt",
                schema: "evalora",
                table: "UserSessions",
                columns: new[] { "UserId", "RevokedAt" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "AccountInvitations",
                schema: "evalora");

            migrationBuilder.DropTable(
                name: "AdminActivities",
                schema: "evalora");

            migrationBuilder.DropTable(
                name: "AttendanceAudits",
                schema: "evalora");

            migrationBuilder.DropTable(
                name: "SystemSettings",
                schema: "evalora");

            migrationBuilder.DropTable(
                name: "UserSessions",
                schema: "evalora");

            migrationBuilder.DropTable(
                name: "ClassSessions",
                schema: "evalora");

            migrationBuilder.DropTable(
                name: "SchoolClosures",
                schema: "evalora");

            migrationBuilder.DropTable(
                name: "TeachingSchedules",
                schema: "evalora");

            migrationBuilder.DropColumn(
                name: "NotifyAccountEmails",
                schema: "evalora",
                table: "AspNetUsers");

            migrationBuilder.DropColumn(
                name: "NotifyAssessmentEmails",
                schema: "evalora",
                table: "AspNetUsers");

            migrationBuilder.DropColumn(
                name: "PendingEmail",
                schema: "evalora",
                table: "AspNetUsers");

            migrationBuilder.DropColumn(
                name: "PendingEmailRequestedAt",
                schema: "evalora",
                table: "AspNetUsers");

            migrationBuilder.DropColumn(
                name: "ThemePreference",
                schema: "evalora",
                table: "AspNetUsers");
        }
    }
}
