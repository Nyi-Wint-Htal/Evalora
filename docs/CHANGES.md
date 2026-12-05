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

## Deleting questions safely
- Question bank cards have a bin button, and the Edit page has a **Delete this question** section. Both ask for confirmation.
- Past attempts and published versions keep their own copy of each question, so deleting never changes past results.
- A delete is refused, with the reason shown, when:
  - the question is linked to an assessment, or
  - it is active and a published assessment's latest version needs more active questions of that subject, level and format than would remain (students could not start). Inactive questions can always be deleted.
- The Edit page shows the reason up front instead of the button, and suggests turning off **Active**.
- Options and accepted answers are deleted with the question in one transaction. The action is logged as `question.deleted` (no personal data). Admins only.

## Long questions (reading comprehension)
- Write the passage, leave a blank line, then the question. Students see the passage in a reading box (body font, 68-character lines, 1.75 line height, line breaks kept) and the last paragraph as the question heading. Long single-paragraph questions also switch to the reading style.
- The same layout is used in the exam, the admin preview, the teacher review and the editor's live preview.
- Question text can now be up to 10,000 characters (was 2,000 in the browser only; now also checked on the server). The text box grows with its content. Line endings are normalised on save.

## Short answer questions (marked by the teacher)
- New format **Short answer**. Students write in a text box (up to 5,000 characters); answers autosave and are restored like other formats.
- Optional **Marking guide** (stored as `"guide"` in the question's configuration). Teachers and admins see it next to the answer when reviewing; it is never sent to students.
- Short answers are not graded automatically: they count as 0 marks until a teacher marks them with the existing manual grading (Correct/Incorrect and points). No database change: "needs marking" means a short answer without a manual grade.
- The review page shows **Needs marking**, a count of answers still to mark, and a **Mark answer** button. Results lists show "N to mark" and a **Mark** button for those submissions.
- Assessments can include short answers in Configure like any other format. Tours (teacher and admin, now version 4) mention marking, reading passages and deleting.

## Shared reading passages
- New **Reading passages** page (Admin sidebar). A passage has an optional title, its text, a subject and a level. Questions of any format can belong to a passage; they are added from the passage page (or chosen in the question editor's "Reading passage" picker) and put in order with the up/down buttons. A passage's questions always use the passage's subject and level.
- Assessments get a **Reading passages** row in Configure: each student gets that many random passages, each followed by all of its active questions in order. Passage questions are never drawn by the per-format rules. Because passages hold different numbers of questions, Configure, Review and the student start page show question and mark totals as a range when they can vary.
- Students see each passage once, in a reading box above its first question ("Read …, then answer questions 3–5"); its other questions have a "Show the passage" fold so it can be reread. The admin preview and the teacher's review page show the passage too. Attempts keep a copy of the passage, so later edits never change past results.
- A passage with questions can't be deleted; the last active question of a passage a published assessment still needs is protected like other questions.
- Migration `V7SharedPassages` is additive: a new `Passages` table and nullable columns on `Questions` and `AttemptQuestions`.

## Question bank filters are remembered
- The question bank and reading passages lists remember their filters for the browser session. Opening a question and going back (or saving it) returns to the same filtered list. **Clear filters** clears them.

## Changing a weekly class edits the whole class
- **Change** on a weekly class now edits the class as a whole: teacher, day, times, linked class, name, notes, and its own **First date** and **Last date**. Past dates are allowed. The old "Change starts on" field, which split a class into an old and a new version, is gone. Classes like PC055 run once, so they don't need versions.
- Lessons that already have attendance marked keep their date and outcome, and take on the new teacher, times and name. If the new dates or day would leave out a marked lesson, the change is refused and the message lists those lessons.
- Unmarked lessons are rebuilt from the new details. Classes that have already ended can be changed too.

## Managing published assessments
- **Change a published assessment:** Configure works after publishing. Saving goes live for new attempts straight away. Once students have used the current version, the change is saved as a new version (v2, v3 …). Attempts already started or finished keep the version, questions, marks and time limit they began with.
- **Unpublish** (Review & publish): students can't start it, and it leaves teachers' libraries. Students already taking it can finish in the same browser and see their result. Teachers see an "Unpublished" badge on their link. Publish it again from the same page. Teachers aren't emailed again when it's republished.
- **Duplicate as a draft** (⋯ menu or Review & publish): a draft copy "Title (copy)" with the same subject, level, time limit and question format.
- **Archive / Restore:** archiving hides an assessment from the list and from teachers' libraries, and stops new starts. Results stay available. Archived assessments are listed under **Archived (N)**, and **Restore** brings one back as a draft.
- **Delete:** an unpublished assessment that no teacher or student has used can now be deleted even after it has been configured. Used assessments are still kept; archive them instead.
- Migration `V8ArchiveAssessments` is additive (`Tests.IsArchived`, `Tests.ArchivedAt`).
