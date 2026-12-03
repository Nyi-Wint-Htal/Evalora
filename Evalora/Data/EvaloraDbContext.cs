using Evalora.Models;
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
    }
}
