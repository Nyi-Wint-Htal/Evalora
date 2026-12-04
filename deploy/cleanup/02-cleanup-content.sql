-- Evalora production cleanup: remove test/demo CONTENT (approved scope).
--
-- Deletes: student attempts and answers, assessment links, tests, test
-- versions and format rules, the question bank (questions, options, accepted
-- answers), subjects and levels.
--
-- Keeps: ALL user accounts and their roles, sessions and invitations, the
-- activity log, roles, system settings, data protection keys, migration
-- history, teaching data, and the whole schema (tables, indexes, constraints,
-- RLS policies, grants).
--
-- Safety:
--   * One DO block = one transaction. Any failed check rolls back everything.
--   * Before deleting, it checks the Super Admin ID and the exact row counts
--     from the approved dry run. If anything changed since, it stops.
--   * Every DELETE must remove exactly the expected number of rows.
--   * dry_run = true (the default) does all the work, then rolls it back and
--     reports what WOULD have been deleted. Set it to false to commit.

DO $cleanup$
DECLARE
    dry_run      constant boolean := true;   -- change to false to commit
    super_id     constant text    := '47f4c445-ea98-452d-8c32-0c490562c7ab';
    n            bigint;
    report       text := '';
BEGIN
    SET LOCAL lock_timeout = '10s';
    SET LOCAL search_path = evalora;

    ---------------------------------------------------------------- pre-checks
    IF NOT EXISTS (
        SELECT 1 FROM "AspNetUsers" u
        JOIN "AspNetUserRoles" ur ON ur."UserId" = u."Id"
        JOIN "AspNetRoles" r ON r."Id" = ur."RoleId"
        WHERE u."Id" = super_id AND r."NormalizedName" = 'SUPERADMIN')
    THEN RAISE EXCEPTION 'ABORTED: Super Admin % not found or not Super Admin', super_id;
    END IF;

    IF (SELECT count(*) FROM "AspNetUserRoles" ur JOIN "AspNetRoles" r ON r."Id" = ur."RoleId"
        WHERE r."NormalizedName" = 'SUPERADMIN') <> 1
    THEN RAISE EXCEPTION 'ABORTED: expected exactly one Super Admin';
    END IF;

    -- Row counts must still match the approved dry run.
    PERFORM 1 FROM (VALUES
        ('SubmissionAnswers',       (SELECT count(*) FROM "SubmissionAnswers"),       48),
        ('AttemptQuestions',        (SELECT count(*) FROM "AttemptQuestions"),        48),
        ('TestAttempts',            (SELECT count(*) FROM "TestAttempts"),             2),
        ('TeacherAssessments',      (SELECT count(*) FROM "TeacherAssessments"),       1),
        ('TestFormatRules',         (SELECT count(*) FROM "TestFormatRules"),          6),
        ('TestVersionQuestions',    (SELECT count(*) FROM "TestVersionQuestions"),     0),
        ('TestVersions',            (SELECT count(*) FROM "TestVersions"),             1),
        ('TestQuestions',           (SELECT count(*) FROM "TestQuestions"),            0),
        ('Tests',                   (SELECT count(*) FROM "Tests"),                    1),
        ('QuestionOptions',         (SELECT count(*) FROM "QuestionOptions"),         98),
        ('QuestionAcceptedAnswers', (SELECT count(*) FROM "QuestionAcceptedAnswers"), 58),
        ('Questions',               (SELECT count(*) FROM "Questions"),               50),
        ('Subjects',                (SELECT count(*) FROM "Subjects"),                 1),
        ('Levels',                  (SELECT count(*) FROM "Levels"),                   2),
        ('AspNetUsers',             (SELECT count(*) FROM "AspNetUsers"),              3)
    ) AS t(name, actual, expected) WHERE actual <> expected;
    IF FOUND THEN
        SELECT string_agg(name || '=' || actual || ' (expected ' || expected || ')', ', ')
        INTO report FROM (VALUES
            ('SubmissionAnswers',       (SELECT count(*) FROM "SubmissionAnswers"),       48),
            ('AttemptQuestions',        (SELECT count(*) FROM "AttemptQuestions"),        48),
            ('TestAttempts',            (SELECT count(*) FROM "TestAttempts"),             2),
            ('TeacherAssessments',      (SELECT count(*) FROM "TeacherAssessments"),       1),
            ('TestFormatRules',         (SELECT count(*) FROM "TestFormatRules"),          6),
            ('TestVersionQuestions',    (SELECT count(*) FROM "TestVersionQuestions"),     0),
            ('TestVersions',            (SELECT count(*) FROM "TestVersions"),             1),
            ('TestQuestions',           (SELECT count(*) FROM "TestQuestions"),            0),
            ('Tests',                   (SELECT count(*) FROM "Tests"),                    1),
            ('QuestionOptions',         (SELECT count(*) FROM "QuestionOptions"),         98),
            ('QuestionAcceptedAnswers', (SELECT count(*) FROM "QuestionAcceptedAnswers"), 58),
            ('Questions',               (SELECT count(*) FROM "Questions"),               50),
            ('Subjects',                (SELECT count(*) FROM "Subjects"),                 1),
            ('Levels',                  (SELECT count(*) FROM "Levels"),                   2),
            ('AspNetUsers',             (SELECT count(*) FROM "AspNetUsers"),              3)
        ) AS t(name, actual, expected) WHERE actual <> expected;
        RAISE EXCEPTION 'ABORTED: data changed since the dry run: %', report;
    END IF;
    report := '';

    -------------------------------------------- deletes (child tables first)
    DELETE FROM "SubmissionAnswers";       GET DIAGNOSTICS n = ROW_COUNT;
    IF n <> 48 THEN RAISE EXCEPTION 'ABORTED: SubmissionAnswers %', n; END IF;
    report := report || 'SubmissionAnswers=' || n;

    DELETE FROM "AttemptQuestions";        GET DIAGNOSTICS n = ROW_COUNT;
    IF n <> 48 THEN RAISE EXCEPTION 'ABORTED: AttemptQuestions %', n; END IF;
    report := report || ', AttemptQuestions=' || n;

    DELETE FROM "TestAttempts";            GET DIAGNOSTICS n = ROW_COUNT;
    IF n <> 2 THEN RAISE EXCEPTION 'ABORTED: TestAttempts %', n; END IF;
    report := report || ', TestAttempts=' || n;

    DELETE FROM "TeacherAssessments";      GET DIAGNOSTICS n = ROW_COUNT;
    IF n <> 1 THEN RAISE EXCEPTION 'ABORTED: TeacherAssessments %', n; END IF;
    report := report || ', TeacherAssessments=' || n;

    DELETE FROM "TestFormatRules";         GET DIAGNOSTICS n = ROW_COUNT;
    IF n <> 6 THEN RAISE EXCEPTION 'ABORTED: TestFormatRules %', n; END IF;
    report := report || ', TestFormatRules=' || n;

    DELETE FROM "TestVersionQuestions";    GET DIAGNOSTICS n = ROW_COUNT;
    IF n <> 0 THEN RAISE EXCEPTION 'ABORTED: TestVersionQuestions %', n; END IF;

    DELETE FROM "TestVersions";            GET DIAGNOSTICS n = ROW_COUNT;
    IF n <> 1 THEN RAISE EXCEPTION 'ABORTED: TestVersions %', n; END IF;
    report := report || ', TestVersions=' || n;

    DELETE FROM "TestQuestions";           GET DIAGNOSTICS n = ROW_COUNT;
    IF n <> 0 THEN RAISE EXCEPTION 'ABORTED: TestQuestions %', n; END IF;

    DELETE FROM "Tests";                   GET DIAGNOSTICS n = ROW_COUNT;
    IF n <> 1 THEN RAISE EXCEPTION 'ABORTED: Tests %', n; END IF;
    report := report || ', Tests=' || n;

    DELETE FROM "QuestionOptions";         GET DIAGNOSTICS n = ROW_COUNT;
    IF n <> 98 THEN RAISE EXCEPTION 'ABORTED: QuestionOptions %', n; END IF;
    report := report || ', QuestionOptions=' || n;

    DELETE FROM "QuestionAcceptedAnswers"; GET DIAGNOSTICS n = ROW_COUNT;
    IF n <> 58 THEN RAISE EXCEPTION 'ABORTED: QuestionAcceptedAnswers %', n; END IF;
    report := report || ', QuestionAcceptedAnswers=' || n;

    DELETE FROM "Questions";               GET DIAGNOSTICS n = ROW_COUNT;
    IF n <> 50 THEN RAISE EXCEPTION 'ABORTED: Questions %', n; END IF;
    report := report || ', Questions=' || n;

    DELETE FROM "Subjects";                GET DIAGNOSTICS n = ROW_COUNT;
    IF n <> 1 THEN RAISE EXCEPTION 'ABORTED: Subjects %', n; END IF;
    report := report || ', Subjects=' || n;

    DELETE FROM "Levels";                  GET DIAGNOSTICS n = ROW_COUNT;
    IF n <> 2 THEN RAISE EXCEPTION 'ABORTED: Levels %', n; END IF;
    report := report || ', Levels=' || n;

    --------------------------------------------------------------- post-checks
    IF (SELECT count(*) FROM "AspNetUsers") <> 3
       OR (SELECT count(*) FROM "AspNetRoles") <> 3
       OR (SELECT count(*) FROM "SystemSettings") <> 1
       OR (SELECT count(*) FROM "DataProtectionKeys") < 1
       OR (SELECT count(*) FROM "__EFMigrationsHistory") <> 2
       OR NOT EXISTS (SELECT 1 FROM "AspNetUserRoles" WHERE "UserId" = super_id)
    THEN RAISE EXCEPTION 'ABORTED: a preserved table changed';
    END IF;

    IF dry_run THEN
        RAISE EXCEPTION 'DRY RUN OK, nothing changed (rolled back). Would delete: %', report;
    END IF;
    RAISE NOTICE 'CLEANUP COMMITTED. Deleted: %', report;
END
$cleanup$;

-- Result (read-only): row counts after the block above.
SELECT t.name AS "table", t.n AS "rows" FROM (VALUES
    ('AspNetUsers',             (SELECT count(*) FROM evalora."AspNetUsers")),
    ('AspNetRoles',             (SELECT count(*) FROM evalora."AspNetRoles")),
    ('SystemSettings',          (SELECT count(*) FROM evalora."SystemSettings")),
    ('DataProtectionKeys',      (SELECT count(*) FROM evalora."DataProtectionKeys")),
    ('__EFMigrationsHistory',   (SELECT count(*) FROM evalora."__EFMigrationsHistory")),
    ('AccountInvitations',      (SELECT count(*) FROM evalora."AccountInvitations")),
    ('AdminActivities',         (SELECT count(*) FROM evalora."AdminActivities")),
    ('Tests',                   (SELECT count(*) FROM evalora."Tests")),
    ('TestAttempts',            (SELECT count(*) FROM evalora."TestAttempts")),
    ('SubmissionAnswers',       (SELECT count(*) FROM evalora."SubmissionAnswers")),
    ('Questions',               (SELECT count(*) FROM evalora."Questions")),
    ('Subjects',                (SELECT count(*) FROM evalora."Subjects")),
    ('Levels',                  (SELECT count(*) FROM evalora."Levels"))
) AS t(name, n);
