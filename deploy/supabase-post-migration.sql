-- Evalora: run after every migration (the deploy workflow does this).
-- Idempotent. Enables row-level security on every table in the "evalora"
-- schema and allows only the evalora_app role through. Supabase API roles
-- (anon, authenticated) have no privileges on this schema anyway; RLS is a
-- second safeguard in case the schema is ever exposed by mistake.

DO $$
DECLARE
    t record;
BEGIN
    FOR t IN
        SELECT tablename FROM pg_tables WHERE schemaname = 'evalora'
    LOOP
        EXECUTE format('ALTER TABLE evalora.%I ENABLE ROW LEVEL SECURITY', t.tablename);

        IF NOT EXISTS (
            SELECT FROM pg_policies
            WHERE schemaname = 'evalora'
              AND tablename = t.tablename
              AND policyname = 'evalora_app_all')
        THEN
            EXECUTE format(
                'CREATE POLICY evalora_app_all ON evalora.%I FOR ALL TO evalora_app USING (true) WITH CHECK (true)',
                t.tablename);
        END IF;
    END LOOP;
END
$$;

-- Re-apply grants in case tables were created before default privileges.
GRANT SELECT, INSERT, UPDATE, DELETE ON ALL TABLES IN SCHEMA evalora TO evalora_app;
GRANT USAGE, SELECT ON ALL SEQUENCES IN SCHEMA evalora TO evalora_app;
