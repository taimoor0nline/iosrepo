-- Run in the disposable migrated database after applying runtime-grants.sql.
BEGIN;
SET LOCAL ROLE axonforge_runtime;
DO $$
BEGIN
    IF NOT EXISTS (SELECT 1 FROM public."__EFMigrationsHistory")
       OR has_schema_privilege(current_user, 'public', 'CREATE')
       OR has_table_privilege(current_user, 'public."__EFMigrationsHistory"', 'UPDATE,INSERT,DELETE,TRUNCATE,TRIGGER,REFERENCES')
       OR has_any_column_privilege(current_user, 'public."__EFMigrationsHistory"', 'UPDATE,INSERT,REFERENCES')
       OR EXISTS (SELECT 1 FROM unnest(ARRAY['stored_evidence_artifacts','identity_events',
           'registry_audit_events','pilot_transitions','purged_observation_keys','retention_schedule_runs',
           'simulation_capture_usage','edge_configuration_releases']) AS t(name)
           WHERE has_table_privilege(current_user,'public.'||t.name,'UPDATE,DELETE,TRUNCATE,TRIGGER,REFERENCES')
              OR has_any_column_privilege(current_user,'public.'||t.name,'UPDATE,REFERENCES')
              OR NOT has_table_privilege(current_user,'public.'||t.name,'SELECT')
              OR NOT has_table_privilege(current_user,'public.'||t.name,'INSERT'))
       OR has_table_privilege(current_user, 'public.organization_catalog', 'UPDATE,DELETE,TRUNCATE,TRIGGER')
       OR has_column_privilege(current_user, 'public.organization_catalog', 'created_at', 'UPDATE')
       OR has_table_privilege(current_user, 'public.scheduled_usage_coordination', 'INSERT,DELETE,TRUNCATE,TRIGGER')
       OR has_any_column_privilege(current_user, 'public.scheduled_usage_coordination', 'INSERT')
       OR NOT has_table_privilege(current_user, 'public.scheduled_usage_coordination', 'UPDATE')
       OR has_table_privilege(current_user, 'public.vision_releases','DELETE,TRUNCATE,TRIGGER,REFERENCES')
       OR has_table_privilege(current_user, 'public.api_rate_limit_windows','TRUNCATE,TRIGGER,REFERENCES')
       OR has_table_privilege(current_user,'public.edge_configuration_deliveries','UPDATE,DELETE,TRUNCATE,TRIGGER,REFERENCES')
       OR has_any_column_privilege(current_user,'public.edge_configuration_deliveries','REFERENCES')
       OR NOT has_table_privilege(current_user,'public.edge_configuration_deliveries','SELECT')
       OR NOT has_table_privilege(current_user,'public.edge_configuration_deliveries','INSERT')
       OR NOT has_column_privilege(current_user,'public.edge_configuration_deliveries','acknowledged_at','UPDATE')
       OR EXISTS (SELECT 1 FROM information_schema.columns
            WHERE table_schema='public' AND table_name='edge_configuration_deliveries'
              AND column_name<>'acknowledged_at' AND has_column_privilege(current_user,
                  'public.edge_configuration_deliveries',column_name,'UPDATE'))
       OR has_table_privilege(current_user, 'public.operational_alert_policies','DELETE,TRUNCATE,TRIGGER,REFERENCES')
       OR has_any_column_privilege(current_user, 'public.operational_alert_policies','REFERENCES')
       OR NOT has_table_privilege(current_user, 'public.operational_alert_policies','SELECT')
       OR NOT has_table_privilege(current_user, 'public.operational_alert_policies','INSERT')
       OR NOT has_table_privilege(current_user, 'public.operational_alert_policies','UPDATE')
       OR NOT has_table_privilege(current_user, 'public.vision_releases','SELECT')
       OR NOT has_table_privilege(current_user, 'public.vision_releases','INSERT')
       OR NOT has_table_privilege(current_user, 'public.vision_releases','UPDATE')
       OR NOT has_table_privilege(current_user, 'public.api_rate_limit_windows','SELECT')
       OR NOT has_table_privilege(current_user, 'public.api_rate_limit_windows','INSERT')
       OR NOT has_table_privilege(current_user, 'public.api_rate_limit_windows','UPDATE')
       OR NOT has_table_privilege(current_user, 'public.api_rate_limit_windows','DELETE')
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

-- Execute actual statements, not just grant introspection. The test transaction
-- rolls back the anonymous synthetic audit event after verifying append access.
DO $$
DECLARE t text; k uuid := gen_random_uuid();
BEGIN
    INSERT INTO public.identity_events(id,action,occurred_at,correlation_id)
        VALUES(k,'login.denied',now(),gen_random_uuid());
    IF NOT EXISTS (SELECT FROM public.identity_events WHERE id=k) THEN
        RAISE EXCEPTION 'Runtime audit append failed';
    END IF;
    FOREACH t IN ARRAY ARRAY['stored_evidence_artifacts','identity_events','registry_audit_events',
        'pilot_transitions','purged_observation_keys','retention_schedule_runs','simulation_capture_usage','edge_configuration_releases']
    LOOP
        BEGIN
            EXECUTE format('DELETE FROM public.%I WHERE false',t);
            RAISE EXCEPTION 'Runtime role can delete append-only history';
        EXCEPTION WHEN insufficient_privilege THEN NULL; END;
        BEGIN
            EXECUTE format('TRUNCATE public.%I CASCADE',t);
            RAISE EXCEPTION 'Runtime role can truncate append-only history';
        EXCEPTION WHEN insufficient_privilege THEN NULL; END;
    END LOOP;
    BEGIN
        UPDATE public.identity_events SET action='changed' WHERE id=k;
        RAISE EXCEPTION 'Runtime role can rewrite audit history';
    EXCEPTION WHEN insufficient_privilege THEN NULL; END;
    UPDATE public.scheduled_usage_coordination SET next_offset=next_offset WHERE false;
    BEGIN
        INSERT INTO public.scheduled_usage_coordination(singleton) VALUES(true);
        RAISE EXCEPTION 'Runtime role can replace coordination singleton';
    EXCEPTION WHEN insufficient_privilege THEN NULL; END;
    BEGIN
        DELETE FROM public.scheduled_usage_coordination WHERE false;
        RAISE EXCEPTION 'Runtime role can delete coordination singleton';
    EXCEPTION WHEN insufficient_privilege THEN NULL; END;
    BEGIN
        DELETE FROM public.vision_releases WHERE false;
        RAISE EXCEPTION 'Runtime role can delete vision release history';
    EXCEPTION WHEN insufficient_privilege THEN NULL; END;
    UPDATE public.edge_configuration_deliveries SET acknowledged_at=acknowledged_at WHERE false;
    BEGIN
        UPDATE public.edge_configuration_deliveries SET payload='changed' WHERE false;
        RAISE EXCEPTION 'Runtime role can rewrite signed delivery';
        EXCEPTION WHEN insufficient_privilege THEN NULL; END;
    BEGIN
        DELETE FROM public.edge_configuration_deliveries WHERE false;
        RAISE EXCEPTION 'Runtime role can delete signed delivery';
        EXCEPTION WHEN insufficient_privilege THEN NULL; END;
    BEGIN
        DELETE FROM public.operational_alert_policies WHERE false;
        RAISE EXCEPTION 'Runtime role can delete alert policy history';
        EXCEPTION WHEN insufficient_privilege THEN NULL; END;
    BEGIN
        TRUNCATE public.api_rate_limit_windows;
        RAISE EXCEPTION 'Runtime role can truncate shared rate limits';
    EXCEPTION WHEN insufficient_privilege THEN NULL; END;
END $$;
ROLLBACK;
