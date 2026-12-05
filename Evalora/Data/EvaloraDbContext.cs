using Evalora.Models;
using Evalora.Models.Teaching;
using Microsoft.AspNetCore.DataProtection.EntityFrameworkCore;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;

namespace Evalora.Data;

public class EvaloraDbContext : IdentityDbContext<ApplicationUser>, IDataProtectionKeyContext
{
    public EvaloraDbContext(DbContextOptions<EvaloraDbContext> options)
        : base(options)
    {
    }
    
    public DbSet<TeacherAssessment> TeacherAssessments =>
        Set<TeacherAssessment>();
    public DbSet<Subject> Subjects => Set<Subject>();
    public DbSet<Level> Levels => Set<Level>();
    public DbSet<Question> Questions => Set<Question>();
    public DbSet<Passage> Passages => Set<Passage>();
    public DbSet<QuestionOption> QuestionOptions => Set<QuestionOption>();

    public DbSet<QuestionAcceptedAnswer> QuestionAcceptedAnswers =>
        Set<QuestionAcceptedAnswer>();

    public DbSet<Test> Tests => Set<Test>();
    public DbSet<TestQuestion> TestQuestions => Set<TestQuestion>();
    public DbSet<TestVersion> TestVersions => Set<TestVersion>();
    public DbSet<TestFormatRule> TestFormatRules => Set<TestFormatRule>();

    public DbSet<TestVersionQuestion> TestVersionQuestions =>
        Set<TestVersionQuestion>();

    public DbSet<TestAttempt> TestAttempts => Set<TestAttempt>();
    public DbSet<AttemptQuestion> AttemptQuestions => Set<AttemptQuestion>();

    public DbSet<SubmissionAnswer> SubmissionAnswers =>
        Set<SubmissionAnswer>();

    // ASP.NET Core Data Protection keys. Stored in the database so that
    // login cookies and antiforgery tokens survive container restarts.
    public DbSet<DataProtectionKey> DataProtectionKeys =>
        Set<DataProtectionKey>();

    // V4: accounts, administration and teaching management
    public DbSet<UserSession> UserSessions => Set<UserSession>();
    public DbSet<AccountInvitation> AccountInvitations => Set<AccountInvitation>();
    public DbSet<AdminActivity> AdminActivities => Set<AdminActivity>();
    public DbSet<StudentClass> StudentClasses => Set<StudentClass>();
    public DbSet<SystemSettings> SystemSettings => Set<SystemSettings>();
    public DbSet<TeachingSchedule> TeachingSchedules => Set<TeachingSchedule>();
    public DbSet<ClassSession> ClassSessions => Set<ClassSession>();
    public DbSet<AttendanceAudit> AttendanceAudits => Set<AttendanceAudit>();
    public DbSet<SchoolClosure> SchoolClosures => Set<SchoolClosure>();
    public DbSet<UserTourProgress> UserTourProgress => Set<UserTourProgress>();

    public const string Schema = "evalora";

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);

        // Keep all tables out of Supabase's API-exposed "public" schema.
        modelBuilder.HasDefaultSchema(Schema);

        // Test creator
        modelBuilder.Entity<Test>()
            .HasOne(t => t.CreatedByUser)
            .WithMany()
            .HasForeignKey(t => t.CreatedByUserId)
            .OnDelete(DeleteBehavior.Restrict);

        // Subjects and levels
        // MySQL compared names without regard to case. On PostgreSQL the
        // InitialPostgres migration adds unique indexes on lower("Name")
        // for Subjects and Levels to keep that behaviour.
        modelBuilder.Entity<Subject>()
            .HasIndex(s => s.Name)
            .IsUnique();

        modelBuilder.Entity<Level>()
            .HasIndex(l => l.Name)
            .IsUnique();
        // Question subject and level
        modelBuilder.Entity<Question>()
            .HasOne(q => q.Subject)
            .WithMany()
            .HasForeignKey(q => q.SubjectId)
            .OnDelete(DeleteBehavior.Restrict);

        modelBuilder.Entity<Question>()
            .HasOne(q => q.Level)
            .WithMany()
            .HasForeignKey(q => q.LevelId)
            .OnDelete(DeleteBehavior.Restrict);
        // Shared reading passages
        modelBuilder.Entity<Passage>()
            .HasOne(p => p.Subject)
            .WithMany()
            .HasForeignKey(p => p.SubjectId)
            .OnDelete(DeleteBehavior.Restrict);

        modelBuilder.Entity<Passage>()
            .HasOne(p => p.Level)
            .WithMany()
            .HasForeignKey(p => p.LevelId)
            .OnDelete(DeleteBehavior.Restrict);

        modelBuilder.Entity<Passage>()
            .Property(p => p.Title)
            .HasMaxLength(200);

        // A passage with questions can't be deleted (the questions must be
        // moved or deleted first), so nothing is ever orphaned silently.
        modelBuilder.Entity<Question>()
            .HasOne(q => q.Passage)
            .WithMany(p => p.Questions)
            .HasForeignKey(q => q.PassageId)
            .OnDelete(DeleteBehavior.Restrict);

        modelBuilder.Entity<Question>()
            .HasIndex(q => new { q.PassageId, q.PassageOrder });

        // Question options
        modelBuilder.Entity<QuestionOption>()
            .HasOne(o => o.Question)
            .WithMany(q => q.Options)
            .HasForeignKey(o => o.QuestionId)
            .OnDelete(DeleteBehavior.Restrict);

        modelBuilder.Entity<QuestionOption>()
            .HasIndex(o => new { o.QuestionId, o.DisplayOrder })
            .IsUnique();

        // Question accepted answers
        modelBuilder.Entity<QuestionAcceptedAnswer>()
            .HasOne(a => a.Question)
            .WithMany(q => q.AcceptedAnswers)
            .HasForeignKey(a => a.QuestionId)
            .OnDelete(DeleteBehavior.Restrict);

        // Tests
        modelBuilder.Entity<Test>()
            .HasOne(t => t.Subject)
            .WithMany(s => s.Tests)
            .HasForeignKey(t => t.SubjectId)
            .OnDelete(DeleteBehavior.Restrict);

        modelBuilder.Entity<Test>()
            .HasOne(t => t.Level)
            .WithMany(l => l.Tests)
            .HasForeignKey(t => t.LevelId)
            .OnDelete(DeleteBehavior.Restrict);

        modelBuilder.Entity<Test>()
            .HasIndex(t => t.PublicId)
            .IsUnique();

        // Test-question relationships
        modelBuilder.Entity<TestQuestion>()
            .HasOne(tq => tq.Test)
            .WithMany(t => t.TestQuestions)
            .HasForeignKey(tq => tq.TestId)
            .OnDelete(DeleteBehavior.Restrict);

        modelBuilder.Entity<TestQuestion>()
            .HasOne(tq => tq.Question)
            .WithMany(q => q.TestQuestions)
            .HasForeignKey(tq => tq.QuestionId)
            .OnDelete(DeleteBehavior.Restrict);

        modelBuilder.Entity<TestQuestion>()
            .HasIndex(tq => new { tq.TestId, tq.QuestionId })
            .IsUnique();

        modelBuilder.Entity<TestQuestion>()
            .HasIndex(tq => new { tq.TestId, tq.SortOrder })
            .IsUnique();

        modelBuilder.Entity<TestQuestion>()
            .Property(tq => tq.Marks)
            .HasPrecision(8, 2);

        // Published test versions
        modelBuilder.Entity<TestVersion>()
            .HasAlternateKey(v => new { v.TestId, v.Id });

        modelBuilder.Entity<TestVersion>()
            .HasOne(v => v.Test)
            .WithMany(t => t.Versions)
            .HasForeignKey(v => v.TestId)
            .OnDelete(DeleteBehavior.Restrict);

        modelBuilder.Entity<TestVersion>()
            .HasIndex(v => new { v.TestId, v.VersionNumber })
            .IsUnique();

        // Assessment format rules
        modelBuilder.Entity<TestFormatRule>()
            .HasOne(r => r.TestVersion)
            .WithMany(v => v.FormatRules)
            .HasForeignKey(r => new { r.TestId, r.TestVersionId })
            .HasPrincipalKey(v => new { v.TestId, v.Id })
            .OnDelete(DeleteBehavior.Restrict);

        modelBuilder.Entity<TestFormatRule>()
            .HasIndex(r => new { r.TestVersionId, r.QuestionType })
            .IsUnique();

        modelBuilder.Entity<TestFormatRule>()
            .Property(r => r.MarksPerQuestion)
            .HasPrecision(8, 2);

        // Version-question snapshots
        modelBuilder.Entity<TestVersionQuestion>()
            .HasAlternateKey(q => new { q.TestVersionId, q.Id });

        modelBuilder.Entity<TestVersionQuestion>()
            .HasOne(q => q.TestVersion)
            .WithMany(v => v.Questions)
            .HasForeignKey(q => q.TestVersionId)
            .OnDelete(DeleteBehavior.Restrict);

        modelBuilder.Entity<TestVersionQuestion>()
            .HasIndex(q => new { q.TestVersionId, q.SortOrder })
            .IsUnique();

        modelBuilder.Entity<TestVersionQuestion>()
            .Property(q => q.Marks)
            .HasPrecision(8, 2);

        // Student attempts
        modelBuilder.Entity<TestAttempt>()
            .HasAlternateKey(a => new
            {
                a.TestId,
                a.TestVersionId,
                a.Id
            });

        modelBuilder.Entity<TestAttempt>()
            .HasOne(a => a.Test)
            .WithMany(t => t.TestAttempts)
            .HasForeignKey(a => a.TestId)
            .OnDelete(DeleteBehavior.Restrict);

        modelBuilder.Entity<TestAttempt>()
            .HasOne(a => a.TestVersion)
            .WithMany(v => v.TestAttempts)
            .HasForeignKey(a => new
            {
                a.TestId,
                a.TestVersionId
            })
            .HasPrincipalKey(v => new
            {
                v.TestId,
                v.Id
            })
            .OnDelete(DeleteBehavior.Restrict);

// Keep one attempt per test and normalized student email.
// This enforces the current application's no-retake rule.
        modelBuilder.Entity<TestAttempt>()
            .HasIndex(a => new
            {
                a.TeacherAssessmentId,
                a.NormalizedEmail
            })
            .IsUnique();

        // Student-facing attempt identifier.
        modelBuilder.Entity<TestAttempt>()
            .HasIndex(a => a.AttemptPublicId)
            .IsUnique();

        // Optimistic concurrency: PostgreSQL's xmin changes on every
        // row update, so a stale writer gets DbUpdateConcurrencyException.
        modelBuilder.Entity<TestAttempt>()
            .Property(a => a.RowVersion)
            .IsRowVersion();

        modelBuilder.Entity<TestAttempt>()
            .Property(a => a.AccessTokenHash)
            .HasMaxLength(64);

        modelBuilder.Entity<TestAttempt>()
            .Property(a => a.ResumeCodeHash)
            .HasMaxLength(64);

// Attempt question snapshots
        modelBuilder.Entity<AttemptQuestion>()
            .HasAlternateKey(q => new
            {
                q.TestAttemptId,
                q.Id
            });

        modelBuilder.Entity<AttemptQuestion>()
            .HasOne(q => q.TestAttempt)
            .WithMany(a => a.Questions)
            .HasForeignKey(q => q.TestAttemptId)
            .OnDelete(DeleteBehavior.Restrict);

        modelBuilder.Entity<AttemptQuestion>()
            .HasIndex(q => new
            {
                q.TestAttemptId,
                q.SortOrder
            })
            .IsUnique();

        modelBuilder.Entity<AttemptQuestion>()
            .Property(q => q.Marks)
            .HasPrecision(8, 2);

// Answers now belong directly to the attempt.
        modelBuilder.Entity<SubmissionAnswer>()
            .HasOne(a => a.TestAttempt)
            .WithMany(t => t.Answers)
            .HasForeignKey(a => a.TestAttemptId)
            .OnDelete(DeleteBehavior.Restrict);

// Each answer must reference a question belonging to the same attempt.
        modelBuilder.Entity<SubmissionAnswer>()
            .HasOne(a => a.AttemptQuestion)
            .WithMany(q => q.SubmissionAnswers)
            .HasForeignKey(a => new
            {
                a.TestAttemptId,
                a.AttemptQuestionId
            })
            .HasPrincipalKey(q => new
            {
                q.TestAttemptId,
                q.Id
            })
            .OnDelete(DeleteBehavior.Restrict);

// One answer per question per attempt.
        modelBuilder.Entity<SubmissionAnswer>()
            .HasIndex(a => new
            {
                a.TestAttemptId,
                a.AttemptQuestionId
            })
            .IsUnique();

        modelBuilder.Entity<SubmissionAnswer>()
            .Property(a => a.AwardedMarks)
            .HasPrecision(8, 2);

        // V6 class codes. Attempts keep their class by id; deleting a class
        // that has attempts is refused (RESTRICT), and nothing cascades.
        modelBuilder.Entity<StudentClass>(c =>
        {
            c.Property(x => x.Name).HasMaxLength(100).IsRequired();
            c.Property(x => x.Code).HasMaxLength(32).IsRequired();
            c.Property(x => x.CodeDisplay).HasMaxLength(40).IsRequired();
            // Codes are the school's own, so two teachers of the same class may
            // share one; a code is only ever resolved within its teacher's classes.
            c.HasIndex(x => new { x.TeacherId, x.Code }).IsUnique();
            c.HasIndex(x => new { x.TeacherId, x.Name }).IsUnique();
            c.HasOne(x => x.Teacher).WithMany().HasForeignKey(x => x.TeacherId).OnDelete(DeleteBehavior.Restrict);
            c.HasOne(x => x.Level).WithMany().HasForeignKey(x => x.LevelId).OnDelete(DeleteBehavior.Restrict);
        });
        modelBuilder.Entity<TestAttempt>()
            .HasOne(a => a.StudentClass)
            .WithMany(c => c.Attempts)
            .HasForeignKey(a => a.StudentClassId)
            .OnDelete(DeleteBehavior.Restrict);

        // V6 manual grading: the automatic grade is kept beside an optional
        // override. Reviewer deletion keeps the override (reviewer = null).
        modelBuilder.Entity<SubmissionAnswer>(answer =>
        {
            answer.Property(a => a.AutoAwardedMarks).HasPrecision(8, 2);
            answer.Property(a => a.ManualAwardedMarks).HasPrecision(8, 2);
            answer.Ignore(a => a.HasManualOverride);
            answer.HasOne(a => a.ManuallyGradedBy)
                .WithMany()
                .HasForeignKey(a => a.ManuallyGradedById)
                .OnDelete(DeleteBehavior.SetNull);
            answer.ToTable(t =>
            {
                t.HasCheckConstraint("CK_SubmissionAnswers_ManualGrade_Pair",
                    "(\"ManualIsCorrect\" IS NULL) = (\"ManualAwardedMarks\" IS NULL)");
                t.HasCheckConstraint("CK_SubmissionAnswers_ManualAwardedMarks_NonNegative",
                    "\"ManualAwardedMarks\" IS NULL OR \"ManualAwardedMarks\" >= 0");
            });
        });

// Result fields on TestAttempt
        modelBuilder.Entity<TestAttempt>()
            .Property(a => a.Score)
            .HasPrecision(8, 2);

        modelBuilder.Entity<TestAttempt>()
            .Property(a => a.MaxScore)
            .HasPrecision(8, 2);
        
        modelBuilder.Entity<TeacherAssessment>()
            .HasOne(ta => ta.Test)
            .WithMany(t => t.TeacherAssessments)
            .HasForeignKey(ta => ta.TestId)
            .OnDelete(DeleteBehavior.Restrict);

        modelBuilder.Entity<TeacherAssessment>()
            .HasOne(ta => ta.Teacher)
            .WithMany()
            .HasForeignKey(ta => ta.TeacherId)
            .OnDelete(DeleteBehavior.Restrict);

        modelBuilder.Entity<TeacherAssessment>()
            .HasIndex(ta => new { ta.TestId, ta.TeacherId })
            .IsUnique();

        modelBuilder.Entity<TeacherAssessment>()
            .HasIndex(ta => ta.PublicId)
            .IsUnique();

        modelBuilder.Entity<TestAttempt>()
            .HasOne(a => a.TeacherAssessment)
            .WithMany(ta => ta.TestAttempts)
            .HasForeignKey(a => a.TeacherAssessmentId)
            .OnDelete(DeleteBehavior.Restrict);
    
        ConfigureAccounts(modelBuilder);
        ConfigureTeaching(modelBuilder);
    }

    private static void ConfigureAccounts(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<ApplicationUser>(u =>
        {
            u.Property(x => x.ThemePreference).HasMaxLength(10).HasDefaultValue(ThemePreferences.System);
            u.Property(x => x.NotifyAccountEmails).HasDefaultValue(true).HasSentinel(true);
            u.Property(x => x.NotifyAssessmentEmails).HasDefaultValue(true).HasSentinel(true);
            u.Property(x => x.PendingEmail).HasMaxLength(256);
        });

        modelBuilder.Entity<UserSession>(s =>
        {
            s.HasOne(x => x.User).WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Cascade);
            s.Property(x => x.IpAddress).HasMaxLength(64);
            s.Property(x => x.UserAgent).HasMaxLength(300);
            s.Property(x => x.RevokedReason).HasMaxLength(100);
            s.HasIndex(x => new { x.UserId, x.RevokedAt });
        });

        modelBuilder.Entity<UserTourProgress>(t =>
        {
            t.HasOne(x => x.User).WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Cascade);
            t.Property(x => x.TourKey).HasMaxLength(32);
            t.Property(x => x.Outcome).HasMaxLength(16);
            // One row per user, tour and version: no duplicates, even under races.
            t.HasIndex(x => new { x.UserId, x.TourKey, x.Version }).IsUnique();
        });

        modelBuilder.Entity<AccountInvitation>(i =>
        {
            i.Property(x => x.Role).HasMaxLength(32);
            i.Property(x => x.Email).HasMaxLength(256);
            i.Property(x => x.NormalizedEmail).HasMaxLength(256);
            i.Property(x => x.FullName).HasMaxLength(100);
            i.Property(x => x.TokenHash).HasMaxLength(64);
            i.HasIndex(x => x.TokenHash).IsUnique();
            // At most one open invitation or activation per address.
            i.HasIndex(x => x.NormalizedEmail).IsUnique()
                .HasFilter("\"AcceptedAt\" IS NULL AND \"RevokedAt\" IS NULL")
                .HasDatabaseName("IX_AccountInvitations_OpenPerEmail");
            i.HasOne(x => x.User).WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Cascade);
            i.HasOne(x => x.CreatedBy).WithMany().HasForeignKey(x => x.CreatedById).OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<AdminActivity>(a =>
        {
            a.Property(x => x.Action).HasMaxLength(64);
            a.Property(x => x.TargetType).HasMaxLength(32);
            a.Property(x => x.TargetId).HasMaxLength(64);
            a.Property(x => x.Summary).HasMaxLength(500);
            a.HasOne(x => x.Actor).WithMany().HasForeignKey(x => x.ActorId).OnDelete(DeleteBehavior.Restrict);
            a.HasIndex(x => x.CreatedAt);
        });

        modelBuilder.Entity<SystemSettings>(s =>
        {
            s.ToTable("SystemSettings", t => t.HasCheckConstraint("CK_SystemSettings_Singleton", "\"Id\" = 1"));
            s.Property(x => x.Id).ValueGeneratedNever();
            s.Property(x => x.SchoolTimeZone).HasMaxLength(64);
            s.Property(x => x.UpdatedById).HasMaxLength(450);
            s.HasData(new SystemSettings
            {
                Id = Models.SystemSettings.SingletonId,
                SchoolTimeZone = Models.SystemSettings.DefaultTimeZone,
                InvitationValidityDays = 7
            });
        });
    }

    private static void ConfigureTeaching(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<TeachingSchedule>(s =>
        {
            s.HasOne(x => x.Teacher).WithMany().HasForeignKey(x => x.TeacherId).OnDelete(DeleteBehavior.Restrict);
            s.HasOne(x => x.ReplacesSchedule).WithMany().HasForeignKey(x => x.ReplacesScheduleId).OnDelete(DeleteBehavior.Restrict);
            s.HasOne(x => x.StudentClass).WithMany(c => c.Schedules).HasForeignKey(x => x.StudentClassId).OnDelete(DeleteBehavior.Restrict);
            s.Property(x => x.Label).HasMaxLength(100);
            s.Property(x => x.Notes).HasMaxLength(500);
            s.Property(x => x.CreatedById).HasMaxLength(450);
            s.HasIndex(x => new { x.TeacherId, x.DayOfWeek });
            s.ToTable(t => t.HasCheckConstraint("CK_TeachingSchedules_Times", "\"EndTime\" > \"StartTime\""));
        });

        modelBuilder.Entity<ClassSession>(c =>
        {
            c.HasOne(x => x.Teacher).WithMany().HasForeignKey(x => x.TeacherId).OnDelete(DeleteBehavior.Restrict);
            c.HasOne(x => x.Schedule).WithMany().HasForeignKey(x => x.ScheduleId).OnDelete(DeleteBehavior.Restrict);
            c.HasOne(x => x.RescheduledFrom).WithOne(x => x.RescheduledTo)
                .HasForeignKey<ClassSession>(x => x.RescheduledFromId).OnDelete(DeleteBehavior.Restrict);
            c.HasOne(x => x.Closure).WithMany().HasForeignKey(x => x.ClosureId).OnDelete(DeleteBehavior.SetNull);
            c.Property(x => x.Label).HasMaxLength(100);
            c.Property(x => x.Notes).HasMaxLength(500);
            c.Property(x => x.StatusNote).HasMaxLength(500);
            c.Property(x => x.StatusChangedById).HasMaxLength(450);
            c.Property(x => x.CreatedById).HasMaxLength(450);
            c.Property(x => x.Version).IsRowVersion();
            // One generated occurrence per weekly schedule per date.
            c.HasIndex(x => new { x.ScheduleId, x.Date }).IsUnique()
                .HasFilter("\"ScheduleId\" IS NOT NULL")
                .HasDatabaseName("IX_ClassSessions_Schedule_Date");
            // A class can be rescheduled to only one replacement.
            c.HasIndex(x => x.RescheduledFromId).IsUnique()
                .HasFilter("\"RescheduledFromId\" IS NOT NULL");
            c.HasIndex(x => x.Date);
            c.HasIndex(x => new { x.TeacherId, x.Date });
            c.ToTable(t => t.HasCheckConstraint("CK_ClassSessions_Times", "\"EndTime\" > \"StartTime\""));
        });

        modelBuilder.Entity<AttendanceAudit>(a =>
        {
            a.HasOne(x => x.ClassSession).WithMany(x => x.AuditEntries).HasForeignKey(x => x.ClassSessionId).OnDelete(DeleteBehavior.Restrict);
            a.HasOne(x => x.ChangedBy).WithMany().HasForeignKey(x => x.ChangedById).OnDelete(DeleteBehavior.Restrict);
            a.Property(x => x.Note).HasMaxLength(500);
            a.HasIndex(x => new { x.ClassSessionId, x.ChangedAt });
        });

        modelBuilder.Entity<SchoolClosure>(h =>
        {
            h.Property(x => x.Name).HasMaxLength(100);
            h.Property(x => x.CreatedById).HasMaxLength(450);
            h.HasIndex(x => x.Date).IsUnique();
        });
    }
}
