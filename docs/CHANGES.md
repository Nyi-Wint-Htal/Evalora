# Changes for the zero-cost deployment

No functionality was removed. Student-facing URLs changed (see "Attempt-link security").

## Database: MySQL → PostgreSQL (Supabase)
- Replaced `MySql.EntityFrameworkCore` with `Npgsql.EntityFrameworkCore.PostgreSQL` 10.0.4. The other Microsoft packages were aligned to 10.0.15.
- All tables now live in the `evalora` schema (`EvaloraDbContext.Schema`), outside Supabase's API-exposed `public` schema.
- Removed the 15 MySQL migrations (they remain in git history) and added one migration, `InitialPostgres`. It adds unique indexes on `lower("Name")` so subject and level names stay unique regardless of case, as they were on MySQL.
- The question bank search uses `ILIKE` (case-insensitive) with LIKE wildcards escaped.

## Hosting (Program.cs)
- Data Protection keys are stored in the database (`DataProtectionKeys` table). Logins and forms survive restarts and redeploys.
- Forwarded headers for Render's TLS proxy. HTTPS redirection doesn't apply to `/healthz`. Cookies are marked Secure in hosted environments.
- Identity lockout is on: 5 failed logins lock the account for 15 minutes.
- Per-IP rate limits on login (10 POSTs per minute) and student start (60 POSTs per minute). Limits are configurable.
- Health checks: `/healthz` (liveness) and `/healthz/ready` (database).
- Structured JSON console logs outside Development, and SQL text is never logged.
- Security headers on every response. Student pages also get `no-store` and `noindex`.
- `IdentitySeeder` no longer crashes when `InitialAdmin` isn't configured.

## Attempt-link security
- Each attempt has a random `AttemptPublicId` (GUID) that's used in URLs. The internal integer id is used only on teacher and admin pages.
- An attempt is bound to the browser that started it through an encrypted HttpOnly cookie. Only a SHA-256 hash of the token is stored. Without the cookie, Take, autosave, Submit and Results are refused.
- Resume code (8 characters, `XXXX-XXXX`): shown to the student on the Take page. Only its hash is stored. Continuing on another device needs email plus code, which moves the attempt to the new browser. Ten wrong codes block resuming until a teacher issues a new code.
- Teachers: **Issue new resume code** for in-progress attempts (Results page), and **Close/Reopen link** (dashboard).

## Submission integrity
- New `AttemptSubmissionService`. Autosave, submit and expiry each run in a transaction that holds a `SELECT … FOR UPDATE` lock on the attempt row. The PostgreSQL `xmin` column is a second safeguard (optimistic concurrency).
- Submission is idempotent: a second submit never regrades.
- An automatic (timeout) submission is accepted only until deadline + 120 seconds (`Assessment:SubmissionGraceSeconds`). Later or manual late submissions are graded from autosaved answers.
- Opening an expired attempt finalises it only after the grace period.
- Autosave now runs for untimed tests too, and retries with backoff during cold starts and network problems.
- Concurrent "start" requests with the same email no longer show an error. They continue the attempt that was created.
- Grading code moved unchanged into `Services/AnswerGrader.cs`.

## New files
- `Dockerfile`, `.dockerignore`, `render.yaml`
- `.github/workflows/ci.yml`, `.github/workflows/deploy.yml`
- `deploy/supabase-setup.sql`, `deploy/supabase-post-migration.sql`
- `docs/backup-repo/.github/workflows/backup.yml` (for a separate private repository)
- `docs/DEPLOYMENT.md`
- `Evalora.Tests/`: 18 integration tests against PostgreSQL

## Question editor: any number of options and answers
- Multiple choice and multiple select have **Add option** and a remove (bin) button on each option. Fill in the blank has **Add accepted answer**. Matching (**Add pair**) and sentence ordering (**Add item**) already worked this way.
- There is no upper limit. Options are lettered A–Z, then AA, AB… Removing a row renumbers the rest, and the Correct choices move with their options, so the right answers are saved.
- Minimums are kept: two options, one accepted answer, two pairs, two items. Empty rows are ignored on save.
- Fill-in-the-blank answers ignore capitals and extra spaces (as before); the hint now says so.
- The question-bank step of the administrator tour mentions the Add buttons.

## Matching: extra answers (no match)
- Below the pairs, **Extra answers (optional, no match)** with **Add extra answer** and remove buttons. Extra answers are mixed into every student's answer list and are never correct: choosing one makes that item wrong. Grading itself is unchanged (it only looks at the pairs).
- Stored in the question's configuration as `"extras"` next to `"pairs"`. Older questions have none. Attempts already started keep the answers they were given.
- Extra answers must be unique and can't repeat a real matching answer (capitals ignored).
- When a question has extra answers, students (and the admin preview) see "Some answers are not used."
- The live preview in the editor now labels its drop-downs for screen readers.
