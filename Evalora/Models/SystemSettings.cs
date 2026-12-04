namespace Evalora.Models;

/// <summary>System-wide settings (single row, Id = 1). Only the Super Admin can change them.</summary>
public class SystemSettings
{
    public const int SingletonId = 1;
    public const string DefaultTimeZone = "Asia/Bangkok";

    public int Id { get; set; } = SingletonId;

    /// <summary>IANA time zone used for teaching schedules and "today".</summary>
    public string SchoolTimeZone { get; set; } = DefaultTimeZone;

    /// <summary>How long administrator invitation and activation links stay valid.</summary>
    public int InvitationValidityDays { get; set; } = 7;

    public DateTime? UpdatedAt { get; set; }
    public string? UpdatedById { get; set; }
}
