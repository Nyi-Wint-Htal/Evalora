# Evalora assessment timer

## What changed
- Admin/Teacher can set an optional assessment time limit (1–1440 minutes) in **Admin > Tests > Configure Test**. Leave it blank for an untimed assessment.
- A fixed UTC deadline is stored on each new student attempt, so refreshing the page does not restart the countdown.
- The student page shows a live countdown and 5-minute / 1-minute warnings.
- Timed attempts autosave answers periodically and shortly after answer changes.
- At expiry, the browser submits the latest answers automatically. The server checks the stored deadline and does not accept further progress saves after expiry.
- If the student closes the page after an autosave and returns after the deadline, the server finalizes the attempt using the latest saved answers.
- Existing attempts and assessments with no configured limit remain untimed.

## Database update
A new EF Core migration was added:
`20261123010000_AddAssessmentTimer`

After opening the solution in an environment with the .NET 10 SDK and EF Core tools installed, run from the `Evalora` project directory:

```bash
dotnet ef database update
```

The migration adds nullable `TimeLimitMinutes` to `Tests` and nullable `DeadlineAt` to `TestAttempts`. Nullable columns preserve existing data and keep existing assessments untimed.

## Suggested manual verification
1. Apply the migration and run the application.
2. Create a draft assessment and configure a 1-minute time limit.
3. Save the configuration, review and publish the assessment, then open its public test link.
4. Start an attempt and confirm the countdown appears.
5. Answer a question, wait for autosave, refresh the page, and confirm the countdown continues rather than restarting and the answer remains.
6. Let the timer expire; confirm the attempt is automatically submitted and the result page opens.
7. Repeat with the time limit blank; confirm no countdown appears and manual submission still works.
8. Verify an already-existing attempt with a null deadline remains untimed.

## Verification limitation
The source changes and client-side JavaScript syntax were checked in this environment. The .NET SDK is not installed here, so a .NET build and EF migration execution could not be run. Apply the migration and build/test in the project's normal .NET 10 development environment before deploying.
