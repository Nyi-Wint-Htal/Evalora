# Attempt review: manual grading and deletion (V6)

The attempt review page (`/Teacher/AttemptReview/{attemptId}`) lets reviewers override the automatic grade of any answer and permanently delete a submission.

## Who can do what

Checked on the server in `Services/AttemptReviewService.cs` for every load, grade change and deletion. Hidden buttons are not the protection.

| Role | View, grade, delete |
|---|---|
| Teacher | Only submissions made through their own assessment links (`TeacherAssessment.TeacherId`). Anything else answers **404**, so its existence isn't revealed. |
| Admin | Any submitted attempt. |
| Super Admin | Any submitted attempt (Super Admins also hold the Admin role). |
| Signed out, or no staff role | Sent to sign-in, or refused. Posts also need a valid antiforgery token. |

Only submitted attempts can be graded or deleted. Attempts still in progress are excluded.

## Manual grading

- Each answer has **Edit grade**. The reviewer chooses Correct or Incorrect and the points, then saves or cancels.
  - Choosing Correct suggests full points, and choosing Incorrect suggests 0. Both can be changed.
- **Points:** from 0 to the question's marks, with at most two decimal places. Anything else is refused with a message and changes nothing.
- **Badges:** an overridden answer shows a **Manual override** badge, its automatic grade, who changed it and when. **Restore automatic grade** removes the override.
- **Recalculation:** after each change, `TestAttempt.Score` becomes the sum of the effective awarded points, and `MaxScore` the sum of the attempt's question marks (the same rule submission uses). The percentage and the correct-answer count follow from these.
- **Where it shows:** results lists, averages and dashboards already read `TestAttempt.Score`, `MaxScore` and `SubmissionAnswer.IsCorrect`, so they show the effective result.
- **Without page reloads:** with JavaScript, the score summary and the card update in place. Without it, the form posts normally and the page reloads.
- **Activity log:** each change is recorded (`attempt.grade`, `attempt.grade-reset`) with the question number and the old and new grade. Answer content is not recorded.

### Stored values (`SubmissionAnswers`)

| Column | Meaning |
|---|---|
| `AutoIsCorrect`, `AutoAwardedMarks` | The automatic grade from submission. A manual override never changes these. |
| `ManualIsCorrect`, `ManualAwardedMarks` | The override. Both are set or both are null (check constraint), and points are ≥ 0 (check constraint). |
| `ManuallyGradedById`, `ManuallyGradedAt` | Who made the override and when. The reviewer reference is set to null if that account is deleted. |
| `IsCorrect`, `AwardedMarks` | The **effective** result: the override if present, otherwise the automatic grade. All score calculations read these. |

## Permanent deletion

**Delete submission** opens a confirmation showing:
- the student's name and email
- the assessment and the submission date
- a warning that deletion can't be undone

Delete stays disabled until the reviewer ticks "I understand…". Without JavaScript, the same confirmation opens at `?confirm=delete`. The server also requires the confirmation field.

**What happens, in one transaction:**
1. The attempt row is locked (`SELECT … FOR UPDATE`).
2. The reviewer's access is checked.
3. That attempt's rows are deleted: `SubmissionAnswers`, then `AttemptQuestions` (each attempt has its own question snapshots), then the `TestAttempts` row.
4. An `attempt.deleted` entry is added to the activity log, with the actor, the time and the attempt id. It holds no student name, email or answers.

**Not touched:** questions, options, accepted answers, tests, test versions, version questions, format rules, teacher links, other students' attempts, or accounts.
- Every statement is filtered by this attempt's id.
- All foreign keys that point to attempts are `RESTRICT`, so nothing cascades.

**Failures and repeats:**
- If any step fails, the whole deletion is rolled back and the reviewer sees an error.
- A second or concurrent delete waits for the lock, finds nothing, and reports that the submission was already deleted.

**Afterwards:** the reviewer returns to the assessment's results list.

## Migration `V6ManualGrading`

Additive only:
- 6 nullable or defaulted columns on `SubmissionAnswers`
- 1 index
- 2 check constraints
- 1 foreign key to `AspNetUsers` with `ON DELETE SET NULL`

It also runs one update that copies each existing answer's `IsCorrect` and `AwardedMarks` into the new `AutoIsCorrect` and `AutoAwardedMarks`. No existing column is changed, and no table is dropped or rewritten.

It deploys with the usual pipeline (EF migration bundle, then `deploy/supabase-post-migration.sql`, whose grants already cover all tables). `Down` removes only what `Up` added, including any manual overrides made since.
