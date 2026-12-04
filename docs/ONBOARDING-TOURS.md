# Onboarding tours (V5)

Guided tours for staff. A tour dims the page, highlights a real element and shows an instruction card beside it. Tours never change data and can be skipped at any time.

## Tours

| Key | Who | Steps | Pages |
|---|---|---|---|
| `teacher` | Teacher | 8 | Teaching workspace, Help menu |
| `admin` | Admin (including Super Admin) | 15 | Overview, Subjects, Levels, Question bank, Assessments, Teachers, Teaching schedule, Daily attendance, Attendance reports |
| `superadmin` | Super Admin | 5 | Administrators, System settings, Activity log |

Teachers can't open the teaching schedule or attendance pages (they're Admin-only). The teacher tour says administrators keep those records rather than pointing at pages teachers can't open.

## When a tour starts

- **Automatically:** on the tour's first page, if the user has never finished or skipped the current version. A link to any other page never pulls anyone into a tour. The admin tour starts on the Overview. The Super Admin tour starts the first time the Super Admin opens Administrators.
- **From the Help menu** (the `?` in the header):
  - *Guide to this page* shows only the steps for the current page and records nothing.
  - *Take the … tour* replays a whole tour.
- **From Help and tours** (`/Help`, also in the sidebar): lists each tour with its status. *Show me* opens a page and guides it.

## Controls

- Next, Back, Skip tour, the × button and Finish.
- **Keyboard:**
  - Arrow keys move between steps.
  - Tab stays inside the card.
  - Escape always ends the tour.
- **While the card is open:** the page behind it is `inert`, and clicks on the dimmed area do nothing.
- **When the tour ends:** focus returns to where it was.
- **Targets that don't exist or are hidden** (an empty list, the closed phone drawer): the card is shown centred with a short note.
- **Moving between pages:** the current step is kept in `sessionStorage`. Reloading the page keeps your place.
- **Layout:**
  - Phones: the card is a sheet docked at the bottom.
  - Wider screens: the card sits beside the element. If no side is clear, it goes in the bottom corner so the element's heading stays visible.
- **Motion:** with reduced motion on, nothing animates.

## Storage

Table `evalora."UserTourProgress"`. Migration `V5OnboardingTours` only adds this table.

| Column | Notes |
|---|---|
| `UserId` | FK to `AspNetUsers`, cascade delete |
| `TourKey`, `Version` | unique together with `UserId`, so one row per user, tour and version |
| `Outcome` | `Completed` or `Skipped`. A replay that is skipped never downgrades `Completed`. |
| `CompletedAt` | first completion |
| `TimesCompleted`, `UpdatedAt` | |

Results are written with a single `INSERT … ON CONFLICT DO UPDATE`, so concurrent requests can't create duplicates. The endpoint is `POST /Help?handler=Record` (antiforgery required). It accepts only tours that belong to the signed-in user's roles.

## Changing a tour

1. Edit `Evalora/Services/Onboarding/TourCatalog.cs`.
2. Point each step at a `data-tour="…"` attribute in the page's markup. List fallbacks after the preferred target.
3. Bump the tour's `Version` if everyone who finished it should see it again.
4. Run `OnboardingTests`. *Every_step_points_at_a_real_page_and_element* fails if a step's page or its preferred element is missing.

## Files

- `Services/Onboarding/TourCatalog.cs`: tour content.
- `Services/Onboarding/TourProgressService.cs`: reading and recording progress.
- `Pages/Help.cshtml` and `Help.cshtml.cs`: the Help page and the record handler.
- `Pages/Shared/_TourData.cshtml`: the tour JSON for the page. Staff layout only, so student exam pages are untouched.
- `wwwroot/js/tour.js` and `wwwroot/css/tour.css`: the tour itself. No third-party library.

## Tour updates: classes and timetable (version 2)

- **Teacher tour (v2):** three new steps on `/Teacher/Classes` (`classes-create`, `classes-weekly`, `classes-how`): creating classes with the school's codes, weekly lessons on one or more days, and editing, deactivating or deleting. The old "ask an administrator" timetable step was replaced. The submissions step mentions results by class.
- **Administrator tour (v2):** the schedule step mentions ticking several days; a new step on `schedule-weekly` explains teacher-added classes, Deactivate/Reactivate and Delete.
- Both versions were bumped, so people who finished the earlier version are offered the updated tour again. "Guide to this page" in the Help menu picks up the new steps automatically.

## Tour updates: class results and compact class list (version 3)

- **Teacher tour (v3):** a new step on `classes-list` explains the compact class list (one row per class, search, deactivated classes folded away). The `classes-how` step now describes the Manage panel.
- **Administrator tour (v3):** a new step on `/Admin/Classes` (`admin-classes`) covers the class list and per-class results. The assessments step mentions filtering results by teacher and class.
