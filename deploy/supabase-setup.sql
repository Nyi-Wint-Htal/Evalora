-- Evalora: one-time Supabase setup. Run in the Supabase SQL Editor as the
-- default "postgres" role BEFORE the first migration.
--
-- 1. Replace REPLACE_WITH_A_LONG_RANDOM_PASSWORD below (use a password
--    manager; 32+ random characters). Do NOT commit the edited file.
-- 2. Run the whole script once.

-- Application schema (kept out of the API-exposed "public" schema).
CREATE SCHEMA IF NOT EXISTS evalora;

-- Least-privilege role used by the running web app.
DO $$
BEGIN
    IF NOT EXISTS (SELECT FROM pg_roles WHERE rolname = 'evalora_app') THEN
        CREATE ROLE evalora_app LOGIN PASSWORD 'REPLACE_WITH_A_LONG_RANDOM_PASSWORD';
    END IF;
END
$$;

ALTER ROLE evalora_app SET search_path = evalora;

-- No access for Supabase API roles or PUBLIC.
REVOKE ALL ON SCHEMA evalora FROM PUBLIC;
DO $$
BEGIN
    IF EXISTS (SELECT FROM pg_roles WHERE rolname = 'anon') THEN
        EXECUTE 'REVOKE ALL ON SCHEMA evalora FROM anon';
    END IF;
    IF EXISTS (SELECT FROM pg_roles WHERE rolname = 'authenticated') THEN
        EXECUTE 'REVOKE ALL ON SCHEMA evalora FROM authenticated';
    END IF;
END
$$;

-- The app can use the schema and read/write data, but not change the schema.
GRANT USAGE ON SCHEMA evalora TO evalora_app;
GRANT SELECT, INSERT, UPDATE, DELETE ON ALL TABLES IN SCHEMA evalora TO evalora_app;
GRANT USAGE, SELECT ON ALL SEQUENCES IN SCHEMA evalora TO evalora_app;

-- Tables created later by migrations (run as "postgres") get the same grants.
ALTER DEFAULT PRIVILEGES FOR ROLE postgres IN SCHEMA evalora
    GRANT SELECT, INSERT, UPDATE, DELETE ON TABLES TO evalora_app;
ALTER DEFAULT PRIVILEGES FOR ROLE postgres IN SCHEMA evalora
    GRANT USAGE, SELECT ON SEQUENCES TO evalora_app;
