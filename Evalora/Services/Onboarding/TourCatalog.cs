using System.Security.Claims;

namespace Evalora.Services.Onboarding;

/// <summary>
/// One step of a tour. <see cref="Page"/> is a Razor page in <see cref="Area"/>;
/// null means "whatever page the user is on" (used for the Help menu step).
/// <see cref="Targets"/> are CSS selectors tried in order; the first visible
/// match is highlighted. With no visible match the card is shown centred.
/// </summary>
public sealed record TourStep(string? Area, string? Page, string[] Targets, string Title, string Body);

public sealed record Tour(string Key, int Version, string Title, string Summary, string Role, IReadOnlyList<TourStep> Steps);

/// <summary>
/// The onboarding tours. Every step points at a real page and a
/// <c>data-tour</c> anchor in its markup (checked by the integration tests).
/// Bump a tour's Version when its content changes enough that people who
/// finished it should see it again.
/// </summary>
public static class TourCatalog
{
    public const string Teacher = "teacher";
    public const string Admin = "admin";
    public const string SuperAdmin = "superadmin";

    private const string HelpTarget = "[data-tour=\"help-menu\"]";

    public static readonly Tour TeacherTour = new(Teacher, 4, "Teacher tour",
        "Your workspace, classes and class codes, weekly lessons, student links and results.", "Teacher",
    [
        new("Teacher", "/Index", ["[data-tour=\"teacher-welcome\"]"],
            "Your teaching workspace",
            "This is your home page. It shows your assessments, how many students are working now and what has been submitted."),
        new("Teacher", "/Index", ["[data-tour=\"teacher-stats\"]"],
            "At a glance",
            "Totals across all of your links: assessments in your workspace, submissions, students in progress and the average score."),
        new("Teacher", "/Index", ["[data-tour=\"teacher-library\"]"],
            "Find published assessments",
            "The assessment library lists assessments an administrator has published that you haven't added yet. Choose Add to workspace to get your own student link."),
        new("Teacher", "/Index", ["[data-tour=\"teacher-link\"]", "[data-tour=\"teacher-mine\"]"],
            "Share your student link",
            "Each assessment in your workspace has a private link. Copy it and send it to your students. Results only include attempts made through your link."),
        new("Teacher", "/Index", ["[data-tour=\"teacher-manage\"]", "[data-tour=\"teacher-mine\"]"],
            "Manage your assessments",
            "Close a link to stop students starting or resuming, and open it again when you're ready. Results opens every attempt made through that link."),
        new("Teacher", "/Index", ["[data-tour=\"teacher-recent\"]"],
            "Review student submissions",
            "New submissions appear here. Open one to see the assessment's results: each student's score and class, their answers, results by class with a CSV download, and a new resume code if a student needs to continue on another device. Short answer questions are marked by you: submissions marked \"to mark\" have answers waiting, and each counts as 0 marks until you mark it."),
        new("Teacher", "/Classes/Index", ["[data-tour=\"classes-create\"]"],
            "Create your classes",
            "Add each class you teach with your school's own class code. Students enter that code when they start an assessment, so create your classes before sharing a link: without a matching code, students can't start."),
        new("Teacher", "/Classes/Index", ["[data-tour=\"classes-weekly\"]"],
            "Weekly lessons",
            "Add when the class meets. Tick every day it meets at the same time, for example Saturday and Sunday. The lessons go straight into the school's teaching timetable, so attendance is tracked without an administrator entering them."),
        new("Teacher", "/Classes/Index", ["[data-tour=\"classes-list\"]"],
            "Your class list",
            "Each class is one row with its code, weekly lessons and a Results button. Use the search box to find a class when you have many. Deactivated classes are folded away at the bottom."),
        new("Teacher", "/Classes/Index", ["[data-tour=\"classes-how\"]"],
            "Edit, deactivate or delete",
            "Manage on a class opens its options: change its details, add or remove weekly lessons, deactivate or delete it. Deactivate stops the code and ends its weekly lessons after today; Delete removes a class no student has used yet."),
        new(null, null, [HelpTarget],
            "Help is always here",
            "Open Help to replay this tour or see a quick guide to any page. Your account settings are in the profile menu."),
    ]);

    public static readonly Tour AdminTour = new(Admin, 5, "Administrator tour",
        "Subjects and levels, the question bank, assessments, teachers, schedules and attendance.", "Admin",
    [
        new("Admin", "/Index", ["[data-tour=\"admin-welcome\"]"],
            "Your command center",
            "The overview shows published assessments, open student links and recent activity. The buttons here start a new assessment or question."),
        new("Admin", "/Index", ["[data-tour=\"admin-quick\"]"],
            "Quick actions",
            "Shortcuts to the jobs you'll do most often: create an assessment, add a question, invite a teacher, or edit subjects and levels."),
        new("Admin", "/Subjects/Index", ["[data-tour=\"catalog-add\"]", "[data-tour=\"catalog-list\"]"],
            "Subjects",
            "Subjects group questions and assessments. Add them here. Deactivating a subject keeps existing content but hides it from new questions and assessments."),
        new("Admin", "/Levels/Index", ["[data-tour=\"catalog-add\"]", "[data-tour=\"catalog-list\"]"],
            "Levels",
            "Levels work the same way. Every question and assessment has one subject and one level."),
        new("Admin", "/Questions/Index", ["[data-tour=\"questions-new\"]"],
            "The question bank",
            "Questions are reusable. Create them here in any of the supported formats, including Short answer, which teachers mark by hand. Add as many options, accepted answers, pairs or items as you need with the Add buttons, and remove extra ones with the bin icon. Matching questions can also have extra answers that match no item. For a passage that only one question uses, write the passage, leave a blank line, then the question: students see the passage in an easy-to-read box."),
        new("Admin", "/Questions/Index", ["[data-tour=\"questions-filter\"]"],
            "Find and maintain questions",
            "Search the question text or filter by format and status. Assessments only draw from active questions that match their subject and level. The bin icon deletes a question; past results keep their copy, and a question an assessment still needs is protected, so deactivate it instead. Your filters are remembered while you open and edit questions, until you clear them."),
        new("Admin", "/Passages/Index", ["[data-tour=\"passages-new\"]", "[data-tour=\"passages-list\"]"],
            "Reading passages",
            "A reading passage is a text, with an optional title, shared by a group of questions, such as true/false or short answer questions about one story. Create the passage, then add its questions from the passage page and put them in order. In Configure, \"Reading passages\" sets how many passages each student gets; every student sees each chosen passage once, followed by all of its questions in order."),
        new("Admin", "/Tests/Index", ["[data-tour=\"tests-new\"]"],
            "Create an assessment",
            "Start with a title, subject, level and time limit. Then configure how many questions of each format each student gets."),
        new("Admin", "/Tests/Index", ["[data-tour=\"tests-list\"]"],
            "Configure, review and publish",
            "Each assessment moves from Configure to Review & publish. Teachers can only use published assessments. A published assessment can still be changed: new attempts use the change, and attempts already started keep their version. The ⋯ menu has Preview as student, Results, Duplicate as a draft and Archive; Review & publish also has Unpublish."),
        new("Admin", "/Teachers/Index", ["[data-tour=\"teachers-list\"]"],
            "Teacher accounts",
            "Add teachers, edit their details, send activation or password reset links, and deactivate accounts. Passwords are never shown to anyone."),
        new("Admin", "/Classes/Index", ["[data-tour=\"admin-classes\"]"],
            "Classes and their results",
            "Every teacher's classes, with submissions and average score. Filter by teacher or search, then open a class to see its results in every assessment and download them as CSV."),
        new("Admin", "/Teaching/Schedule", ["[data-tour=\"schedule-actions\"]"],
            "Teaching schedule",
            "Add weekly classes that repeat automatically (tick several days for a class that meets more than once a week), or one-off classes for extra lessons. The Change button edits the whole class, including its first and last dates (past dates are fine). Lessons with attendance already marked keep their outcome and show the new details."),
        new("Admin", "/Teaching/Schedule", ["[data-tour=\"schedule-weekly\"]"],
            "Deactivate or delete a weekly class",
            "Classes teachers add from their Classes page appear here marked Added by teacher. Deactivate stops a class after a date and keeps its attendance; it can be reactivated later. Delete removes it and all its recorded classes permanently."),
        new("Admin", "/Teaching/Schedule", ["[data-tour=\"schedule-closures\"]"],
            "School closures",
            "Mark holidays and closures so classes on those days are cancelled by the school and nobody is counted absent."),
        new("Admin", "/Teaching/Attendance", ["[data-tour=\"attendance-day\"]"],
            "Daily attendance",
            "Pick a day and teacher, then record each class as conducted, teacher absent, teacher cancelled or school cancelled. Corrections need a note and are kept in the history."),
        new("Admin", "/Teaching/Reports", ["[data-tour=\"reports-filters\"]"],
            "Attendance reports",
            "Daily and monthly figures for each teacher, calculated from the class records. The formulas are explained at the bottom of the page."),
        new("Admin", "/Teaching/Reports", ["[data-tour=\"reports-export\"]"],
            "Export to CSV",
            "Download the class list or the summary as a spreadsheet for the period and teacher you've chosen."),
        new(null, null, [HelpTarget],
            "Help is always here",
            "Open Help to replay a tour or get a quick guide to the page you're on."),
    ]);

    public static readonly Tour SuperAdminTour = new(SuperAdmin, 1, "Super Admin tour",
        "Administrators, their access, system settings and the activity log.", "SuperAdmin",
    [
        new("Admin", "/Admins/Index", ["[data-tour=\"admins-add\"]"],
            "Add administrators",
            "Only you can add administrators. Invite them by email or create the account and share an activation link."),
        new("Admin", "/Admins/Index", ["[data-tour=\"admins-list\"]"],
            "Manage administrator access",
            "Every administrator has the same access. Choose Manage to edit their details, send a reset link, deactivate the account or remove administrator access. Your own account can't be demoted or deactivated."),
        new("Admin", "/Admins/Index", ["[data-tour=\"admins-invites\"]"],
            "Open invitations",
            "Invitations that haven't been accepted yet. You can reissue or revoke them, and each link works only once."),
        new("Admin", "/Settings/Index", ["[data-tour=\"settings-form\"]"],
            "System settings",
            "The school time zone decides which day is today for attendance. You can also set how long invitation and activation links stay valid."),
        new("Admin", "/Activity/Index", ["[data-tour=\"activity-log\"]", "[data-tour=\"activity-filters\"]"],
            "Activity log",
            "Every account and access change by an administrator is recorded here, newest first. Entries can't be edited or deleted."),
    ]);

    public static readonly IReadOnlyList<Tour> All = [TeacherTour, AdminTour, SuperAdminTour];

    public static Tour? Find(string? key) => All.FirstOrDefault(t => t.Key == key);

    /// <summary>Tours this user may take, primary tour first.</summary>
    public static IReadOnlyList<Tour> For(ClaimsPrincipal user)
    {
        var list = new List<Tour>();
        if (user.IsInRole("Admin")) list.Add(AdminTour);
        if (user.IsInRole("SuperAdmin") && user.IsInRole("Admin")) list.Add(SuperAdminTour);
        if (user.IsInRole("Teacher")) list.Add(TeacherTour);
        return list;
    }
}
