-- Run in the disposable migrated database after applying runtime-grants.sql.
BEGIN;
SET LOCAL ROLE axonforge_runtime;
DO $$
BEGIN
    IF NOT EXISTS (SELECT 1 FROM public."__EFMigrationsHistory")
       OR has_schema_privilege(current_user, 'public', 'CREATE')
       OR has_table_privilege(current_user, 'public."__EFMigrationsHistory"', 'UPDATE,INSERT,DELETE,TRUNCATE')
       OR has_table_privilege(current_user, 'public.pilot_transitions', 'UPDATE,DELETE,TRUNCATE')
       OR has_table_privilege(current_user, 'public.stored_evidence_artifacts', 'UPDATE,DELETE,TRUNCATE')
       OR has_table_privilege(current_user, 'public.identity_events', 'UPDATE,DELETE,TRUNCATE')
       OR NOT has_table_privilege(current_user, 'public.oem_profile_revisions', 'UPDATE')
       OR NOT has_table_privilege(current_user, 'public.pilot_transitions', 'INSERT')
       OR NOT has_table_privilege(current_user, 'public.observations', 'DELETE')
       OR NOT has_column_privilege(current_user, 'public.organization_catalog', 'name', 'UPDATE')
       OR has_column_privilege(current_user, 'public.organization_catalog', 'id', 'UPDATE')
       OR has_table_privilege(current_user, 'public.identity_workspace_links', 'DELETE')
       OR has_table_privilege(current_user, 'public.identity_invitations', 'DELETE')
       OR NOT has_table_privilege(current_user, 'public.identity_account_roles', 'DELETE')
       OR NOT has_function_privilege(current_user, 'public.identity_permissions(uuid,uuid,uuid)', 'EXECUTE')
       OR EXISTS (SELECT 1 FROM pg_tables WHERE schemaname='public' AND tablename<>'release_smoke'
           AND NOT has_table_privilege(current_user, format('%I.%I',schemaname,tablename), 'SELECT'))
    THEN RAISE EXCEPTION 'Unexpected AxonForge runtime privileges';
    END IF;
END $$;
ROLLBACK;
