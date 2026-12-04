-- Evalora production cleanup: DRY-RUN REPORT (read-only).
--
-- One SELECT statement built from read-only CTEs: it cannot insert, update or
-- delete anything. Run it in the Supabase SQL editor (or psql) and export the
-- result. Student email addresses are never printed in full, only as
-- domains with counts.
--
-- Columns: section, item, detail, value.
--   identity  - the Super Admin account that will be preserved (must be exactly one)
--   user      - every other account (proposed for deletion; review each one)
--   table     - per-table totals, rows proposed for deletion and rows kept
--   subject / level / test / question-set / student-domain - content to review
--   blocker   - rows that must be removed or reassigned because of RESTRICT FKs
--   preserve  - records that are kept regardless
--   check     - sanity checks (anything not 'ok' needs review)

WITH
super_role AS (
    SELECT "Id" FROM evalora."AspNetRoles" WHERE "NormalizedName" = 'SUPERADMIN'
),
supers AS (
    SELECT u.* FROM evalora."AspNetUsers" u
    JOIN evalora."AspNetUserRoles" ur ON ur."UserId" = u."Id"
    WHERE ur."RoleId" IN (SELECT "Id" FROM super_role)
),
keep_user AS (
    -- Only defined when there is exactly one Super Admin.
    SELECT "Id" FROM supers WHERE (SELECT count(*) FROM supers) = 1
),
user_roles AS (
    SELECT ur."UserId", string_agg(r."Name", '+' ORDER BY r."Name") AS roles
    FROM evalora."AspNetUserRoles" ur JOIN evalora."AspNetRoles" r ON r."Id" = ur."RoleId"
    GROUP BY ur."UserId"
),
del_users AS (
    SELECT "Id" FROM evalora."AspNetUsers" WHERE "Id" NOT IN (SELECT "Id" FROM keep_user)
),
attempt_domains AS (
    SELECT lower(split_part(coalesce("StudentEmail", ''), '@', 2)) AS domain,
           count(*) AS attempts,
           count(DISTINCT "NormalizedEmail") AS students,
           count(*) FILTER (WHERE "IsCompleted") AS completed,
           count(*) FILTER (WHERE "StudentName" ~* '(test|demo|sample|example|student ?[0-9])'
                               OR "StudentEmail" ~* '(test|demo|sample|example)') AS test_like,
           min("StartedAt") AS first_at, max("StartedAt") AS last_at
    FROM evalora."TestAttempts" GROUP BY 1
),
report AS (
    -- 1. Super Admin identity
    SELECT 1 AS s, 'identity'::text AS section, 'super-admin-count'::text AS item, ''::text AS detail,
           (SELECT count(*) FROM supers)::text AS value
    UNION ALL
    SELECT 1, 'identity', 'super-admin', 'id=' || u."Id",
           'username=' || coalesce(u."UserName", '') || '; email=' || coalesce(u."Email", '') ||
           '; email_confirmed=' || u."EmailConfirmed" || '; active=' || u."IsActive" ||
           '; has_password=' || (u."PasswordHash" IS NOT NULL) ||
           '; roles=' || coalesce((SELECT roles FROM user_roles WHERE "UserId" = u."Id"), '') ||
           '; active_sessions=' || (SELECT count(*) FROM evalora."UserSessions" s WHERE s."UserId" = u."Id" AND s."RevokedAt" IS NULL)
    FROM supers u

    -- 2. Every other account (proposed for deletion)
    UNION ALL
    SELECT 2, 'user', coalesce(u."UserName", '(no username)'), 'id=' || u."Id",
           'name=' || coalesce(u."FullName", '') || '; email=' || coalesce(u."Email", '') ||
           '; roles=' || coalesce(ur.roles, '(none)') || '; active=' || u."IsActive" ||
           '; email_confirmed=' || u."EmailConfirmed" || '; has_password=' || (u."PasswordHash" IS NOT NULL) ||
           '; tests_created=' || (SELECT count(*) FROM evalora."Tests" t WHERE t."CreatedByUserId" = u."Id") ||
           '; links=' || (SELECT count(*) FROM evalora."TeacherAssessments" ta WHERE ta."TeacherId" = u."Id") ||
           '; attempts_on_links=' || (SELECT count(*) FROM evalora."TestAttempts" a JOIN evalora."TeacherAssessments" ta ON ta."Id" = a."TeacherAssessmentId" WHERE ta."TeacherId" = u."Id") ||
           '; last_seen=' || coalesce((SELECT max(s."LastSeenAt")::text FROM evalora."UserSessions" s WHERE s."UserId" = u."Id"), 'never (since V4)')
    FROM evalora."AspNetUsers" u LEFT JOIN user_roles ur ON ur."UserId" = u."Id"
    WHERE u."Id" IN (SELECT "Id" FROM del_users)

    -- 3. Per-table scope: total | delete | keep
    UNION ALL
    SELECT 3, 'table', t.name, 'total | delete | keep', t.total || ' | ' || t.del || ' | ' || (t.total - t.del)
    FROM (VALUES
        ('AspNetUsers',             (SELECT count(*) FROM evalora."AspNetUsers"),             (SELECT count(*) FROM del_users)),
        ('AspNetUserRoles',         (SELECT count(*) FROM evalora."AspNetUserRoles"),         (SELECT count(*) FROM evalora."AspNetUserRoles" WHERE "UserId" IN (SELECT "Id" FROM del_users))),
        ('AspNetUserClaims',        (SELECT count(*) FROM evalora."AspNetUserClaims"),        (SELECT count(*) FROM evalora."AspNetUserClaims" WHERE "UserId" IN (SELECT "Id" FROM del_users))),
        ('AspNetUserLogins',        (SELECT count(*) FROM evalora."AspNetUserLogins"),        (SELECT count(*) FROM evalora."AspNetUserLogins" WHERE "UserId" IN (SELECT "Id" FROM del_users))),
        ('AspNetUserTokens',        (SELECT count(*) FROM evalora."AspNetUserTokens"),        (SELECT count(*) FROM evalora."AspNetUserTokens" WHERE "UserId" IN (SELECT "Id" FROM del_users))),
        ('UserSessions',            (SELECT count(*) FROM evalora."UserSessions"),            (SELECT count(*) FROM evalora."UserSessions" WHERE "UserId" IN (SELECT "Id" FROM del_users))),
        ('AccountInvitations',      (SELECT count(*) FROM evalora."AccountInvitations"),      (SELECT count(*) FROM evalora."AccountInvitations")),
        ('AdminActivities',         (SELECT count(*) FROM evalora."AdminActivities"),         (SELECT count(*) FROM evalora."AdminActivities" WHERE "ActorId" IN (SELECT "Id" FROM del_users))),
        ('SubmissionAnswers',       (SELECT count(*) FROM evalora."SubmissionAnswers"),       (SELECT count(*) FROM evalora."SubmissionAnswers")),
        ('AttemptQuestions',        (SELECT count(*) FROM evalora."AttemptQuestions"),        (SELECT count(*) FROM evalora."AttemptQuestions")),
        ('TestAttempts',            (SELECT count(*) FROM evalora."TestAttempts"),            (SELECT count(*) FROM evalora."TestAttempts")),
        ('TeacherAssessments',      (SELECT count(*) FROM evalora."TeacherAssessments"),      (SELECT count(*) FROM evalora."TeacherAssessments")),
        ('TestFormatRules',         (SELECT count(*) FROM evalora."TestFormatRules"),         (SELECT count(*) FROM evalora."TestFormatRules")),
        ('TestVersionQuestions',    (SELECT count(*) FROM evalora."TestVersionQuestions"),    (SELECT count(*) FROM evalora."TestVersionQuestions")),
        ('TestVersions',            (SELECT count(*) FROM evalora."TestVersions"),            (SELECT count(*) FROM evalora."TestVersions")),
        ('TestQuestions',           (SELECT count(*) FROM evalora."TestQuestions"),           (SELECT count(*) FROM evalora."TestQuestions")),
        ('Tests',                   (SELECT count(*) FROM evalora."Tests"),                   (SELECT count(*) FROM evalora."Tests")),
        ('QuestionOptions',         (SELECT count(*) FROM evalora."QuestionOptions"),         (SELECT count(*) FROM evalora."QuestionOptions")),
        ('QuestionAcceptedAnswers', (SELECT count(*) FROM evalora."QuestionAcceptedAnswers"), (SELECT count(*) FROM evalora."QuestionAcceptedAnswers")),
        ('Questions',               (SELECT count(*) FROM evalora."Questions"),               (SELECT count(*) FROM evalora."Questions")),
        ('Subjects',                (SELECT count(*) FROM evalora."Subjects"),                (SELECT count(*) FROM evalora."Subjects")),
        ('Levels',                  (SELECT count(*) FROM evalora."Levels"),                  (SELECT count(*) FROM evalora."Levels")),
        ('AttendanceAudits',        (SELECT count(*) FROM evalora."AttendanceAudits"),        (SELECT count(*) FROM evalora."AttendanceAudits")),
        ('ClassSessions',           (SELECT count(*) FROM evalora."ClassSessions"),           (SELECT count(*) FROM evalora."ClassSessions")),
        ('TeachingSchedules',       (SELECT count(*) FROM evalora."TeachingSchedules"),       (SELECT count(*) FROM evalora."TeachingSchedules")),
        ('SchoolClosures',          (SELECT count(*) FROM evalora."SchoolClosures"),          (SELECT count(*) FROM evalora."SchoolClosures")),
        ('AspNetRoles',             (SELECT count(*) FROM evalora."AspNetRoles"),             0::bigint),
        ('AspNetRoleClaims',        (SELECT count(*) FROM evalora."AspNetRoleClaims"),        0::bigint),
        ('DataProtectionKeys',      (SELECT count(*) FROM evalora."DataProtectionKeys"),      0::bigint),
        ('SystemSettings',          (SELECT count(*) FROM evalora."SystemSettings"),          0::bigint),
        ('__EFMigrationsHistory',   (SELECT count(*) FROM evalora."__EFMigrationsHistory"),   0::bigint)
    ) AS t(name, total, del)

    -- 4. Content to review before it is deleted
    UNION ALL
    SELECT 4, 'subject', s."Name", 'id=' || s."Id" || '; active=' || s."IsActive" || '; created=' || s."CreatedAt"::date,
           'questions=' || (SELECT count(*) FROM evalora."Questions" q WHERE q."SubjectId" = s."Id") ||
           '; tests=' || (SELECT count(*) FROM evalora."Tests" t WHERE t."SubjectId" = s."Id")
    FROM evalora."Subjects" s
    UNION ALL
    SELECT 4, 'level', l."Name", 'id=' || l."Id" || '; active=' || l."IsActive" || '; created=' || l."CreatedAt"::date,
           'questions=' || (SELECT count(*) FROM evalora."Questions" q WHERE q."LevelId" = l."Id") ||
           '; tests=' || (SELECT count(*) FROM evalora."Tests" t WHERE t."LevelId" = l."Id")
    FROM evalora."Levels" l
    UNION ALL
    SELECT 5, 'test', t."Title",
           'id=' || t."Id" || '; published=' || t."IsPublished" || '; created=' || t."CreatedAt"::date ||
           '; by=' || coalesce((SELECT "UserName" FROM evalora."AspNetUsers" u WHERE u."Id" = t."CreatedByUserId"), '?'),
           'versions=' || (SELECT count(*) FROM evalora."TestVersions" v WHERE v."TestId" = t."Id") ||
           '; links=' || (SELECT count(*) FROM evalora."TeacherAssessments" ta WHERE ta."TestId" = t."Id") ||
           '; attempts=' || (SELECT count(*) FROM evalora."TestAttempts" a WHERE a."TestId" = t."Id") ||
           '; completed=' || (SELECT count(*) FROM evalora."TestAttempts" a WHERE a."TestId" = t."Id" AND a."IsCompleted") ||
           '; attempt_dates=' || coalesce((SELECT min(a."StartedAt")::date || '..' || max(a."StartedAt")::date FROM evalora."TestAttempts" a WHERE a."TestId" = t."Id"), 'none')
    FROM evalora."Tests" t
    UNION ALL
    SELECT 6, 'question-set', coalesce(s."Name", '?') || ' / ' || coalesce(l."Name", '?'), 'subject / level',
           'questions=' || count(q."Id") || '; active=' || count(q."Id") FILTER (WHERE q."IsActive") ||
           '; used_in_tests=' || count(q."Id") FILTER (WHERE EXISTS (SELECT 1 FROM evalora."TestQuestions" tq WHERE tq."QuestionId" = q."Id")) ||
           '; created=' || min(q."CreatedAt")::date || '..' || max(q."CreatedAt")::date
    FROM evalora."Questions" q
    LEFT JOIN evalora."Subjects" s ON s."Id" = q."SubjectId"
    LEFT JOIN evalora."Levels" l ON l."Id" = q."LevelId"
    GROUP BY s."Name", l."Name"
    UNION ALL
    SELECT 7, 'student-domain', CASE WHEN domain = '' THEN '(no email)' ELSE domain END, 'attempts | students | completed | test-like names/emails',
           attempts || ' | ' || students || ' | ' || completed || ' | ' || test_like || '; dates=' || first_at::date || '..' || last_at::date
    FROM attempt_domains

    -- 5. FK blockers (RESTRICT) that the cleanup must handle explicitly
    UNION ALL
    SELECT 8, 'blocker', 'AdminActivities by accounts being deleted', 'ActorId RESTRICT -> AspNetUsers',
           (SELECT count(*) FROM evalora."AdminActivities" WHERE "ActorId" IN (SELECT "Id" FROM del_users))::text
    UNION ALL
    SELECT 8, 'blocker', 'AccountInvitations created by accounts being deleted', 'CreatedById RESTRICT -> AspNetUsers',
           (SELECT count(*) FROM evalora."AccountInvitations" WHERE "CreatedById" IN (SELECT "Id" FROM del_users))::text
    UNION ALL
    SELECT 8, 'blocker', 'Tests created by the Super Admin', 'removed with all tests; not a blocker for keeping the account',
           (SELECT count(*) FROM evalora."Tests" WHERE "CreatedByUserId" IN (SELECT "Id" FROM keep_user))::text
    UNION ALL
    SELECT 8, 'blocker', 'Attendance rows changed by the Super Admin', 'removed with all attendance data',
           (SELECT count(*) FROM evalora."AttendanceAudits" WHERE "ChangedById" IN (SELECT "Id" FROM keep_user))::text

    -- 6. Preserved regardless
    UNION ALL
    SELECT 9, 'preserve', 'roles', '', (SELECT string_agg("Name", ', ' ORDER BY "Name") FROM evalora."AspNetRoles")
    UNION ALL
    SELECT 9, 'preserve', 'super-admin roles/claims/logins/tokens', '',
           (SELECT count(*) FROM evalora."AspNetUserRoles" WHERE "UserId" IN (SELECT "Id" FROM keep_user)) || ' roles; ' ||
           (SELECT count(*) FROM evalora."AspNetUserClaims" WHERE "UserId" IN (SELECT "Id" FROM keep_user)) || ' claims; ' ||
           (SELECT count(*) FROM evalora."AspNetUserLogins" WHERE "UserId" IN (SELECT "Id" FROM keep_user)) || ' logins; ' ||
           (SELECT count(*) FROM evalora."AspNetUserTokens" WHERE "UserId" IN (SELECT "Id" FROM keep_user)) || ' tokens; ' ||
           (SELECT count(*) FROM evalora."UserSessions" WHERE "UserId" IN (SELECT "Id" FROM keep_user)) || ' sessions; ' ||
           (SELECT count(*) FROM evalora."AdminActivities" WHERE "ActorId" IN (SELECT "Id" FROM keep_user)) || ' activity log entries'
    UNION ALL
    SELECT 9, 'preserve', 'system settings', '',
           coalesce((SELECT 'time_zone=' || "SchoolTimeZone" || '; link_days=' || "InvitationValidityDays" FROM evalora."SystemSettings" WHERE "Id" = 1), 'MISSING')
    UNION ALL
    SELECT 9, 'preserve', 'data protection keys', 'sign-in cookies, antiforgery, reset tokens',
           (SELECT count(*) FROM evalora."DataProtectionKeys")::text
    UNION ALL
    SELECT 9, 'preserve', 'migrations', '',
           (SELECT count(*) || ' applied; latest ' || max("MigrationId") FROM evalora."__EFMigrationsHistory")

    -- 7. Sanity checks
    UNION ALL
    SELECT 10, 'check', 'exactly one Super Admin', '', CASE WHEN (SELECT count(*) FROM supers) = 1 THEN 'ok' ELSE 'REVIEW: ' || (SELECT count(*) FROM supers) || ' found' END
    UNION ALL
    SELECT 10, 'check', 'Super Admin is active, confirmed and has a password', '',
           CASE WHEN EXISTS (SELECT 1 FROM supers WHERE "IsActive" AND "EmailConfirmed" AND "PasswordHash" IS NOT NULL) THEN 'ok' ELSE 'REVIEW' END
    UNION ALL
    SELECT 10, 'check', 'Super Admin also holds Admin', '',
           CASE WHEN EXISTS (SELECT 1 FROM supers u JOIN user_roles ur ON ur."UserId" = u."Id" WHERE ur.roles LIKE '%Admin%' AND ur.roles <> 'SuperAdmin') THEN 'ok' ELSE 'REVIEW' END
    UNION ALL
    SELECT 10, 'check', 'tables outside the known list', 'new tables would not be covered',
           coalesce((SELECT string_agg(tablename, ', ') FROM pg_tables WHERE schemaname = 'evalora' AND tablename NOT IN (
               'AccountInvitations','AdminActivities','AspNetRoleClaims','AspNetRoles','AspNetUserClaims','AspNetUserLogins','AspNetUserRoles',
               'AspNetUserTokens','AspNetUsers','AttemptQuestions','AttendanceAudits','ClassSessions','DataProtectionKeys','Levels',
               'QuestionAcceptedAnswers','QuestionOptions','Questions','SchoolClosures','Subjects','SubmissionAnswers','SystemSettings',
               'TeacherAssessments','TeachingSchedules','TestAttempts','TestFormatRules','TestQuestions','TestVersionQuestions','TestVersions',
               'Tests','UserSessions','__EFMigrationsHistory')), 'ok (none)')
)
SELECT section, item, detail, value FROM report ORDER BY s, section, item;
