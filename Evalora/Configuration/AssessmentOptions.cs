namespace Evalora.Configuration;

public class AssessmentOptions
{
    public const string SectionName = "Assessment";

    // How long after a timed attempt's deadline the server still accepts
    // the browser's automatic (timeout) submission. Covers network delays
    // and a cold start of the hosting instance.
    public int SubmissionGraceSeconds { get; set; } = 120;

    // Wrong resume-code entries allowed per attempt before resuming on a
    // new device is blocked until a teacher issues a new code.
    public int MaxFailedResumeAttempts { get; set; } = 10;
}
