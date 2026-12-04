# Evalora deployment runbook (Render Free + Supabase Free)

This runbook covers a **pilot deployment for one institution**. Successfully deploying does not make Evalora production-ready. See "Known limitations" at the end.

Choices made for this deployment:
- Hosting: Render **Singapore** and Supabase **Southeast Asia (Singapore, ap-southeast-1)**
- Time zone: `TZ=Asia/Bangkok`
- The GitHub repository is public, and backups run from a separate private repository.
- Late automatic submissions get a 120-second grace period after the deadline.

---

## 0. Before the first push (do this once)

1. **Rotate exposed passwords.** The original project archive contained a local MySQL root password and the initial admin password in `appsettings.Development.json`. Treat both as exposed and don't reuse them anywhere.
2. **Check the git history before publishing.** If any `appsettings.Development.json` or other password was ever committed, start a fresh history. Removing the file in a new commit doesn't remove it from history.
   ```bash
   git log --all -p | grep -inE "password|pwd=|connectionstrings" | head
   ```
3. In the GitHub repository settings, enable **secret scanning** and **push protection**. Both are free for public repositories.

---

## 1. Supabase (database)

1. Create a project in the **Southeast Asia (Singapore)** region. Use a strong database password and keep it in a password manager.
2. Under **Project Settings → Database**:
   - Turn on **Enforce SSL on incoming connections**.
   - Download the **SSL certificate** (CA). Commit it as `deploy/supabase-ca.crt`. It's a public certificate, not a secret.
   - Note the **Session pooler** connection details (port **5432**, IPv4). Don't use the direct connection: it's IPv6-only on the free plan, and Render's outbound connections are IPv4.
3. Under **Project Settings → Data API**: Evalora doesn't use the Data API. Either turn it off, or make sure `evalora` is **not** in the exposed schemas.
4. In the **SQL Editor**, open `deploy/supabase-setup.sql`, replace the placeholder password for `evalora_app` with a long random password, and run it. Don't commit the edited file.
5. The first deployment (step 4) creates the tables and enables row-level security. RLS allows only `evalora_app`.

### Connection strings

Use the host and project reference shown in the Supabase dashboard.

**App: Render env var `ConnectionStrings__EvaloraConnection`** (restricted role):
```
Host=<pooler-host>;Port=5432;Database=postgres;Username=evalora_app.<project-ref>;Password=<evalora_app password>;SSL Mode=VerifyFull;Root Certificate=/app/certs/supabase-ca.crt;Search Path=evalora;Maximum Pool Size=10;Minimum Pool Size=0;Connection Idle Lifetime=60;Timeout=15;Command Timeout=30;Gss Encryption Mode=Disable
```

**Migrations: GitHub secret `SUPABASE_MIGRATOR_CONNECTION`** (owner role, Npgsql format):
```
Host=<pooler-host>;Port=5432;Database=postgres;Username=postgres.<project-ref>;Password=<database password>;SSL Mode=Require;Timeout=30;Command Timeout=300;Gss Encryption Mode=Disable
```

**GitHub secret `SUPABASE_MIGRATOR_URL`** (same role, libpq URL, used by `psql`):
```
postgresql://postgres.<project-ref>:<url-encoded password>@<pooler-host>:5432/postgres?sslmode=require
```

The two migrator secrets use `SSL Mode=Require` because the GitHub runner doesn't have the CA file. The connection is still encrypted. The app itself uses `VerifyFull`.

---

## 2. Render (web app)

1. On Render, choose **New → Blueprint** and select this repository. `render.yaml` creates a **free** Docker web service in **Singapore** with health check path `/healthz` and `autoDeploy: false`.
2. Enter the secret environment variables when prompted:
   - `ConnectionStrings__EvaloraConnection`: the app connection string from step 1
   - `InitialAdmin__Email`, `InitialAdmin__FullName`, `InitialAdmin__Password`: **first deployment only**
   - Email (optional, see [Email](#email-resend) below): `Email__Resend__ApiKey`, `Email__Resend__From`, `App__PublicUrl`
3. Under **Settings → Deploy Hook**, copy the hook URL and save it as the GitHub secret `RENDER_DEPLOY_HOOK_URL`. Treat it like a password, because anyone holding it can trigger deploys.

---

### Email (Resend)

Evalora sends invitations, activation and password-reset links, email-change confirmations and notices through [Resend](https://resend.com) when these environment variables are set on Render:

| Variable | Value |
|---|---|
| `Email__Resend__ApiKey` | A Resend API key. Create one under **API Keys** with **Sending access** only. It's a secret: enter it only in the Render dashboard. |
| `Email__Resend__From` | The sender address, e.g. `no-reply@school.example`. Its domain must be verified in Resend (**Domains**, add the DNS records Resend shows). |
| `Email__Resend__FromName` | Optional. Display name, default `Evalora`. |
| `Email__Resend__ReplyTo` | Optional. Where replies go, e.g. the school office. |
| `App__PublicUrl` | The site's address, e.g. `https://evalora-2tve.onrender.com`. Links in emails start with it. |

1. Set the variables, then redeploy (or restart) the service.
2. Sign in as the Super Admin, open **System settings** and check that **Email delivery** says *Configured · Sent with Resend*.
3. Choose **Send a test email**. It goes to your own address. If Resend refuses it, Render's log has a line starting `Resend rejected message` with the reason (usually an unverified domain).

Without a verified domain, Resend only accepts `onboarding@resend.dev` as the sender and only delivers to the Resend account owner's address. That's enough for the test email, not for invitations to other people.

If `Email__Resend__ApiKey` isn't set, the SMTP settings (`Email__Smtp__Host`, `__Port`, `__Username`, `__Password`, `__From`) are used instead; if neither is set, email is off. Message bodies (which hold single-use links) and the API key are never logged.

---

## 3. GitHub

1. Under **Settings → Environments**, create `production`. Add yourself as a required reviewer if you want to approve each deploy.
2. Add these secrets to the `production` environment:
   - `SUPABASE_MIGRATOR_CONNECTION`
   - `SUPABASE_MIGRATOR_URL`
   - `RENDER_DEPLOY_HOOK_URL`
3. Workflows:
   - **CI** (`.github/workflows/ci.yml`) runs on every push and pull request. It builds, checks that the EF model matches the migrations, runs the integration tests against PostgreSQL 17, and builds the Docker image.
   - **Deploy** (`.github/workflows/deploy.yml`) runs after CI succeeds on `main`, or manually. It runs the migration bundle, then `deploy/supabase-post-migration.sql` (RLS and grants), then calls the Render deploy hook for the same commit.
   - Secrets are only available to the `production` deploy job. Pull requests from forks can't read them.

---

## 4. First deployment

1. Push to `main`, wait for CI to pass, then let **Deploy** run (approve it if you set reviewers).
2. Watch Render's logs. Expect `Initial Admin account created...`.
3. Log in as the admin and **change the password** (Account → Manage).
4. **Delete** the `InitialAdmin__Password` environment variable on Render. On later starts the app logs `InitialAdmin is not configured; skipping Admin bootstrap.` if the email is removed too. That message is normal.
5. Run the checks in [Testing checklist](#7-testing-checklist).

---

## 5. Backups (separate PRIVATE repository)

The Supabase Free plan has no downloadable backups. Backups come only from this workflow.

1. Create a **private** repository, for example `evalora-backups`.
2. Copy `docs/backup-repo/.github/workflows/backup.yml` into it, and commit `certs/supabase-ca.crt`.
3. Add these secrets to the private repository:
   - `SUPABASE_BACKUP_DB_URL`: `postgresql://postgres.<ref>:<pw>@<pooler-host>:5432/postgres?sslmode=verify-full&sslrootcert=/certs/supabase-ca.crt`
   - `BACKUP_PASSPHRASE`: a long random passphrase. **Also keep a copy outside GitHub**, or the backups can't be decrypted.
4. The workflow runs nightly at 02:17 Bangkok time and keeps encrypted artifacts for 90 days.
5. **Run it by hand right after every assessment session** (Actions → Database backup → Run workflow, label `after-session`).
6. Weekly: download the latest artifact to storage the institution already controls.
7. GitHub disables scheduled workflows in repositories with no activity for 60 days. Check before each term that the backup is still running.

### Restore procedure (test it monthly and before the pilot)

```bash
# 1. Decrypt
gpg --decrypt --output evalora.dump evalora-<stamp>.dump.gpg
```

2. Prepare the target: either a fresh Supabase project (your second free project) or a local `docker run postgres:17`. Run `deploy/supabase-setup.sql` there.

```bash
# 3. Restore. Two messages are expected and harmless:
#    'schema "evalora" already exists' and, on servers older than 17,
#    'unrecognized configuration parameter "transaction_timeout"'.
docker run --rm -v "$PWD:/w" postgres:17 \
  pg_restore --no-owner --no-privileges -d "<target libpq URL>" /w/evalora.dump
```

```bash
# 4. Re-apply RLS and grants
psql "<target libpq URL>" -f deploy/supabase-post-migration.sql
```

5. Point Render's `ConnectionStrings__EvaloraConnection` at the restored database (if it's a new Supabase project) and redeploy.
6. Log in, open a teacher's results, and confirm student attempts are there.

This exact procedure (dump with pg_dump 17, encrypt, decrypt, restore into a fresh database with the setup script, RLS script, and the app running as `evalora_app`) was rehearsed during implementation.

---

## 6. Day-to-day operation

- **Cold starts:** Render Free stops the service after about 15 minutes without requests, and the first request can take up to about a minute. Teachers should open the site 1–2 minutes before a session. Don't set up automated pings; they're not allowed under this plan. Students' answers are autosaved every 15 seconds and on every change (timed and untimed tests alike), and a restart no longer invalidates their forms.
- **Supabase pause:** a free project pauses after about a week with no activity. After holidays, open the Supabase dashboard and **restore** the project before the first session.
- **Links:** teachers can **close** a student link on their dashboard. A closed link stops new attempts and resumes, but keeps results.
- **Lost resume code:** on the teacher's Results page, under "In-progress attempts", choose **Issue new resume code**. The code is shown once, and the old code stops working.
- **Logs:** Render → Logs, as JSON lines. Student emails and answers aren't logged; search by `AttemptId`.
- **Diagnostics:** `/healthz` returns 200 if the app is up, without touching the database. `/healthz/ready` also checks the database.

---

## 7. Testing checklist

Automated (CI, `dotnet test`): 18 integration tests against real PostgreSQL. They cover:
- attempt-link isolation (another browser can't view, save, submit, or see results)
- resume codes and their lockout
- closed links
- answer keys never sent to the browser
- case-insensitive subject names
- Data Protection keys stored in the database
- 20 parallel autosaves
- autosave racing submit, 15 rounds
- parallel submits
- parallel starts
- the grace period and late submissions
- expiry finalisation
- autosave for untimed tests

Manual, on the deployed site:
- [ ] Log in as admin, restart the service from the Render dashboard, and confirm you're still logged in.
- [ ] Start a test as a student, wait more than 15 minutes (until the service sleeps), then submit. It should succeed.
- [ ] Open the student link in a second browser with the same email. It should ask for the resume code, and the correct code should continue the attempt.
- [ ] A timed test auto-submits at zero. Results appear for the teacher.
- [ ] Times are shown in Bangkok time.
- [ ] A Supabase anon-key REST request to any Evalora table fails.
- [ ] The backup workflow produces an artifact, and a restore drill succeeds.
- [ ] Load test before the pilot: 30–50 simulated students starting and submitting within one minute. Record the p95 latency and error rate; that's the realistic capacity of Render Free.

---

## 8. Known limitations (not production-ready)

- **Render Free:** one instance with about 0.1 CPU and 512 MB. It sleeps when idle, has cold starts, monthly hour and bandwidth caps, no persistent disk, no shell, and no uptime guarantee.
- **Supabase Free:** about 500 MB database. It pauses after inactivity, has no backups or point-in-time recovery of its own, and no uptime guarantee.
- **Backups:** up to 24 hours of data can be lost, unless you run the manual backup after each session.
- **Student identity is self-declared** (name and email). This isn't suitable for high-stakes examinations.
- **Data Protection keys are stored unencrypted** in the database. Anyone with database access could forge sessions, but they'd already be able to read all the data.
- **Email is optional.** Without it, admins share invitation, activation and reset links by hand. See [Email](#email-resend).
- **Alerting:** there's no monitoring or alerting beyond Render's email notifications.
- **Data protection review:** no formal review of consent, retention or deletion of student records has been done yet.
