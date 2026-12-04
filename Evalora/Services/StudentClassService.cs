using System.Security.Cryptography;
using Evalora.Data;
using Evalora.Models;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Evalora.Services;

/// <summary>
/// Teachers' classes and their codes. Every teacher-side method is scoped to
/// the signed-in teacher's own classes; the student side only ever resolves a
/// typed code against the assessment link the student opened.
/// </summary>
public class StudentClassService
{
    // No 0/O, 1/I/L: codes are read aloud and copied from a board.
    public const string Alphabet = "ABCDEFGHJKMNPQRSTUVWXYZ23456789";
    public const int CodeLength = 8;
    public const int NameMaxLength = 100;

    private readonly EvaloraDbContext _db;
    private readonly TimeProvider _time;

    public StudentClassService(EvaloraDbContext db, TimeProvider time)
    {
        _db = db;
        _time = time;
    }

    // ------------------------------------------------------------------
    // Codes
    // ------------------------------------------------------------------

    /// <summary>8 characters from a 31-symbol alphabet (about 40 bits), from a cryptographic RNG.</summary>
    public static string GenerateCode() =>
        new(Enumerable.Range(0, CodeLength).Select(_ => Alphabet[RandomNumberGenerator.GetInt32(Alphabet.Length)]).ToArray());

    /// <summary>Upper-cases and removes spaces and dashes. Returns null unless the result could be a code.</summary>
    public static string? Normalize(string? input)
    {
        if (string.IsNullOrWhiteSpace(input)) return null;
        var code = new string(input.Where(c => !char.IsWhiteSpace(c) && c != '-').ToArray()).ToUpperInvariant();
        return code.Length == CodeLength && code.All(c => Alphabet.Contains(c)) ? code : null;
    }

    public static string Format(string code) =>
        code.Length == CodeLength ? $"{code[..4]}-{code[4..]}" : code;

    // ------------------------------------------------------------------
    // Student side
    // ------------------------------------------------------------------

    public enum Problem { None, Missing, NotFound, Inactive, NotForThisAssessment, DoesNotMatchAttempt }

    public static string Message(Problem problem) => problem switch
    {
        Problem.Missing => "Enter your class code.",
        Problem.Inactive => "This class code is no longer active. Ask your teacher for the current code.",
        Problem.NotForThisAssessment => "This class code can't be used for this assessment. Check with your teacher.",
        Problem.DoesNotMatchAttempt => "This isn't the class code you started this assessment with.",
        // One message for unknown codes and codes of other teachers, so the
        // form never reveals that a code exists elsewhere.
        _ => "We couldn't find that class code for this assessment. Check the code with your teacher."
    };

    /// <summary>
    /// Resolves a typed code for a new attempt on <paramref name="link"/>. The
    /// class must belong to the link's teacher, be active, and (if it has a
    /// level) match the assessment's level. Nothing from the student but the
    /// code itself is trusted.
    /// </summary>
    public async Task<(StudentClass? Class, Problem Problem)> ResolveForNewAttemptAsync(string? input, TeacherAssessment link, Test test)
    {
        if (string.IsNullOrWhiteSpace(input)) return (null, Problem.Missing);
        if (Normalize(input) is not string code) return (null, Problem.NotFound);

        var found = await _db.StudentClasses.AsNoTracking().FirstOrDefaultAsync(c => c.Code == code);
        if (found is null || found.TeacherId != link.TeacherId) return (null, Problem.NotFound);
        if (!found.IsActive) return (null, Problem.Inactive);
        if (found.LevelId is int level && level != test.LevelId) return (null, Problem.NotForThisAssessment);
        return (found, Problem.None);
    }

    /// <summary>
    /// For resuming an unfinished attempt. If it already has a class, the
    /// code must be that class's current code (even if the class was since
    /// deactivated, so a student isn't locked out mid-assessment). An attempt
    /// started before class codes existed takes the class of a valid code.
    /// </summary>
    public async Task<(StudentClass? Class, Problem Problem)> ResolveForResumeAsync(string? input, TestAttempt attempt, TeacherAssessment link, Test test)
    {
        if (attempt.StudentClassId is not int classId) return await ResolveForNewAttemptAsync(input, link, test);
        if (string.IsNullOrWhiteSpace(input)) return (null, Problem.Missing);
        var current = await _db.StudentClasses.AsNoTracking().FirstOrDefaultAsync(c => c.Id == classId);
        return current is not null && Normalize(input) == current.Code ? (current, Problem.None) : (null, Problem.DoesNotMatchAttempt);
    }

    // ------------------------------------------------------------------
    // Teacher side (always scoped to the owner)
    // ------------------------------------------------------------------

    public IQueryable<StudentClass> OwnedBy(string teacherId) =>
        _db.StudentClasses.Where(c => c.TeacherId == teacherId);

    public sealed record Result(bool Ok, string? Error = null, StudentClass? Class = null);

    private async Task<string?> ValidateAsync(string teacherId, string? name, int? levelId, int? exceptId)
    {
        name = name?.Trim();
        if (string.IsNullOrEmpty(name)) return "Enter a class name.";
        if (name.Length > NameMaxLength) return $"Use at most {NameMaxLength} characters.";
        var lower = name.ToLowerInvariant();
        if (await OwnedBy(teacherId).AnyAsync(c => c.Id != exceptId && c.Name.ToLower() == lower))
            return "You already have a class with this name.";
        if (levelId is int l && !await _db.Levels.AnyAsync(x => x.Id == l)) return "Choose a level from the list.";
        return null;
    }

    public async Task<Result> CreateAsync(string teacherId, string? name, int? levelId)
    {
        if (await ValidateAsync(teacherId, name, levelId, null) is string error) return new Result(false, error);
        var now = _time.GetUtcNow().UtcDateTime;
        var cls = new StudentClass { TeacherId = teacherId, Name = name!.Trim(), LevelId = levelId, IsActive = true, CreatedAt = now, CodeChangedAt = now };
        _db.StudentClasses.Add(cls);
        try
        {
            await SaveWithFreshCodeAsync(cls);
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            // Same name created at the same moment (double submit).
            _db.ChangeTracker.Clear();
            return new Result(false, "You already have a class with this name.");
        }
        return new Result(true, Class: cls);
    }

    public async Task<Result> UpdateAsync(string teacherId, int classId, string? name, int? levelId)
    {
        var cls = await OwnedBy(teacherId).FirstOrDefaultAsync(c => c.Id == classId);
        if (cls is null) return new Result(false);
        if (await ValidateAsync(teacherId, name, levelId, classId) is string error) return new Result(false, error, cls);
        cls.Name = name!.Trim();
        cls.LevelId = levelId;
        await _db.SaveChangesAsync();
        return new Result(true, Class: cls);
    }

    public async Task<Result> SetActiveAsync(string teacherId, int classId, bool active)
    {
        var cls = await OwnedBy(teacherId).FirstOrDefaultAsync(c => c.Id == classId);
        if (cls is null) return new Result(false);
        cls.IsActive = active;
        await _db.SaveChangesAsync();
        return new Result(true, Class: cls);
    }

    /// <summary>Issues a new code. The old code stops working; past attempts keep the class (by id).</summary>
    public async Task<Result> RegenerateAsync(string teacherId, int classId)
    {
        var cls = await OwnedBy(teacherId).FirstOrDefaultAsync(c => c.Id == classId);
        if (cls is null) return new Result(false);
        cls.CodeChangedAt = _time.GetUtcNow().UtcDateTime;
        await SaveWithFreshCodeAsync(cls);
        return new Result(true, Class: cls);
    }

    // A new random code; on the (astronomically rare) unique-index collision,
    // draw again. The unique index is the guarantee, not the pre-check.
    private async Task SaveWithFreshCodeAsync(StudentClass cls)
    {
        for (var attempt = 0; ; attempt++)
        {
            string code;
            do { code = GenerateCode(); } while (await _db.StudentClasses.AnyAsync(c => c.Code == code && c.Id != cls.Id));
            cls.Code = code;
            try
            {
                await _db.SaveChangesAsync();
                return;
            }
            catch (DbUpdateException ex) when (attempt < 5 &&
                ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation, ConstraintName: var name } &&
                name is not null && name.Contains("Code", StringComparison.Ordinal))
            {
                // Retry with another code.
            }
        }
    }
}
