using System.ComponentModel.DataAnnotations;
using Evalora.Services.Teaching;
using Microsoft.AspNetCore.Mvc;

namespace Evalora.Areas.Admin.Pages.Teaching;

public class OneOffClassModel : TeachingPageModel
{
    public OneOffClassModel(ClassSessionService sessions, SchoolClock clock) : base(sessions, clock) { }

    public class InputModel
    {
        [Required(ErrorMessage = "Choose a teacher.")]
        public string? TeacherId { get; set; }

        [Required(ErrorMessage = "Choose a date.")]
        public DateOnly? Date { get; set; }

        [Required(ErrorMessage = "Enter a start time.")]
        public TimeOnly? Start { get; set; }

        [Required(ErrorMessage = "Enter an end time.")]
        public TimeOnly? End { get; set; }

        [StringLength(100)]
        public string? Label { get; set; }

        [StringLength(500)]
        public string? Notes { get; set; }
    }

    [BindProperty] public InputModel Input { get; set; } = new();

    public async Task OnGetAsync(string? teacher, string? date)
    {
        await LoadTeachersAsync();
        Input = new InputModel { TeacherId = ValidTeacher(teacher), Date = ParseDate(date) ?? Clock.Today };
    }

    public async Task<IActionResult> OnPostAsync()
    {
        await LoadTeachersAsync();
        if (Input.Start is TimeOnly st && Input.End is TimeOnly en && en <= st)
            ModelState.AddModelError("Input.End", "The end time must be after the start time.");
        if (!ModelState.IsValid) return Page();
        var result = await Sessions.AddOneOffAsync(Input.TeacherId!, Input.Date!.Value, Input.Start!.Value, Input.End!.Value,
            Input.Label, Input.Notes, ActorId);
        if (!result.Ok)
        {
            ModelState.AddModelError(string.Empty, result.Error!);
            return Page();
        }
        TempData["SuccessMessage"] = $"One-off class added on {Input.Date:dddd d MMMM yyyy}.";
        return RedirectToPage("/Teaching/Attendance", new { date = Iso(Input.Date!.Value) });
    }
}
