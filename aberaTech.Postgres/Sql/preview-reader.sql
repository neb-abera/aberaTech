-- The role `make up-live` copies the production fitness database as: read
-- rows, and nothing else.
--
-- Run once in the `fitness` database on abera-postgres, as the Entra
-- administrator, after least-privilege.sql. Safe to run again. The role
-- cannot log in. The administrator is a member, and scripts/up-live.sh
-- passes `--role` to pg_dump, so the copy runs with these rights alone, in
-- a read-only transaction. README.md beside this file has the setup and its
-- rollback. The role names default to production's. The integration test
-- (DatabasePreviewReaderTests) sets its own as session settings:
--
--   SET abera.reader_role = '<reader>'; SET abera.owner_role = '<owner>';
--
-- What it gets: CONNECT on `fitness`, USAGE on schema public, SELECT on
-- every table and sequence, now and in future tables the owner creates.
-- No INSERT, UPDATE, DELETE, TRUNCATE, or DDL, and nothing in `scheduling`.
DO $grants$
DECLARE
    reader     text := coalesce(nullif(current_setting('abera.reader_role', true), ''), 'abera-preview-reader');
    owner_role text := coalesce(nullif(current_setting('abera.owner_role', true), ''), 'abera-migrator');
    db         text := current_database();
BEGIN
    IF db = 'scheduling' THEN
        RAISE EXCEPTION 'The preview copies fitness only. Run this in the fitness database.';
    END IF;

    -- The administrator holds no membership in the owner since 2026-09-26.
    -- Granting on its tables and setting its default privileges needs one,
    -- so it is held for this block alone and revoked at the end.
    EXECUTE format('GRANT %I TO CURRENT_USER WITH INHERIT TRUE, SET TRUE', owner_role);

    IF NOT EXISTS (SELECT 1 FROM pg_roles WHERE rolname = reader) THEN
        EXECUTE format('CREATE ROLE %I NOLOGIN', reader);
    END IF;

    EXECUTE format('REVOKE ALL ON ALL TABLES IN SCHEMA public FROM %I', reader);
    EXECUTE format('REVOKE ALL ON ALL SEQUENCES IN SCHEMA public FROM %I', reader);

    EXECUTE format('GRANT CONNECT ON DATABASE %I TO %I', db, reader);
    EXECUTE format('GRANT USAGE ON SCHEMA public TO %I', reader);
    EXECUTE format('GRANT SELECT ON ALL TABLES IN SCHEMA public TO %I', reader);
    EXECUTE format('GRANT SELECT ON ALL SEQUENCES IN SCHEMA public TO %I', reader);

    EXECUTE format(
        'ALTER DEFAULT PRIVILEGES FOR ROLE %I IN SCHEMA public GRANT SELECT ON TABLES TO %I',
        owner_role, reader);
    EXECUTE format(
        'ALTER DEFAULT PRIVILEGES FOR ROLE %I IN SCHEMA public GRANT SELECT ON SEQUENCES TO %I',
        owner_role, reader);

    EXECUTE format('GRANT %I TO CURRENT_USER WITH INHERIT FALSE, SET TRUE', reader);

    EXECUTE format('REVOKE %I FROM CURRENT_USER', owner_role);
END
$grants$;
