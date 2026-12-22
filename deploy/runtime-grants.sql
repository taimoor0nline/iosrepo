-- Apply as the schema owner after migration. Provision the dedicated login and
-- its credentials separately. No password or global default grants belong here.
BEGIN;
SET LOCAL search_path = pg_catalog, public;
DO $$
BEGIN
    IF NOT EXISTS (
        SELECT 1 FROM pg_roles r WHERE r.rolname='axonforge_runtime' AND r.rolcanlogin
        AND NOT (r.rolsuper OR r.rolcreaterole OR r.rolcreatedb OR r.rolreplication OR r.rolbypassrls)
        AND NOT EXISTS (SELECT 1 FROM pg_auth_members m WHERE m.member=r.oid)
        AND NOT has_schema_privilege(r.oid, 'public', 'CREATE')
        AND NOT has_database_privilege(r.oid,current_database(),'CREATE')
        AND NOT EXISTS (SELECT 1 FROM pg_class c WHERE c.relowner=r.oid)
    ) THEN RAISE EXCEPTION 'Provision a dedicated unprivileged axonforge_runtime login first';
    END IF;
    IF has_table_privilege('axonforge_runtime','public."__EFMigrationsHistory"','INSERT,UPDATE,DELETE,TRUNCATE,TRIGGER,REFERENCES')
       OR has_any_column_privilege('axonforge_runtime','public."__EFMigrationsHistory"','INSERT,UPDATE,REFERENCES')
       OR EXISTS (SELECT 1 FROM unnest(ARRAY['stored_evidence_artifacts','identity_events',
            'registry_audit_events','pilot_transitions','purged_observation_keys','retention_schedule_runs',
            'simulation_capture_usage','edge_configuration_releases']) AS t(name)
            WHERE has_table_privilege('axonforge_runtime','public.'||t.name,'UPDATE,DELETE,TRUNCATE,TRIGGER,REFERENCES')
               OR has_any_column_privilege('axonforge_runtime','public.'||t.name,'UPDATE,REFERENCES'))
       OR has_table_privilege('axonforge_runtime','public.organization_catalog','UPDATE,DELETE,TRUNCATE,TRIGGER')
       OR has_column_privilege('axonforge_runtime','public.organization_catalog','id','UPDATE')
       OR has_column_privilege('axonforge_runtime','public.organization_catalog','created_at','UPDATE')
       OR has_table_privilege('axonforge_runtime','public.scheduled_usage_coordination','INSERT,DELETE,TRUNCATE,TRIGGER')
       OR has_any_column_privilege('axonforge_runtime','public.scheduled_usage_coordination','INSERT')
       OR has_table_privilege('axonforge_runtime','public.vision_releases','DELETE,TRUNCATE,TRIGGER,REFERENCES')
       OR has_any_column_privilege('axonforge_runtime','public.vision_releases','REFERENCES')
       OR has_table_privilege('axonforge_runtime','public.edge_configuration_deliveries','UPDATE,DELETE,TRUNCATE,TRIGGER,REFERENCES')
       OR has_any_column_privilege('axonforge_runtime','public.edge_configuration_deliveries','REFERENCES')
       OR EXISTS (SELECT 1 FROM information_schema.columns
            WHERE table_schema='public' AND table_name='edge_configuration_deliveries'
              AND column_name<>'acknowledged_at' AND has_column_privilege('axonforge_runtime',
                  'public.edge_configuration_deliveries',column_name,'UPDATE'))
       OR has_table_privilege('axonforge_runtime','public.operational_alert_policies','DELETE,TRUNCATE,TRIGGER,REFERENCES')
       OR has_any_column_privilege('axonforge_runtime','public.operational_alert_policies','REFERENCES')
       OR has_table_privilege('axonforge_runtime','public.api_rate_limit_windows','TRUNCATE,TRIGGER,REFERENCES')
       OR has_any_column_privilege('axonforge_runtime','public.api_rate_limit_windows','REFERENCES')
    THEN RAISE EXCEPTION 'Runtime role has excessive existing privileges';
    END IF;
END $$;

GRANT USAGE ON SCHEMA public TO axonforge_runtime;
GRANT SELECT ON public."__EFMigrationsHistory" TO axonforge_runtime;
GRANT SELECT, INSERT ON public.identity_events, public.registry_audit_events, public.pilot_transitions,
    public.stored_evidence_artifacts, public.purged_observation_keys, public.retention_schedule_runs,
    public.simulation_capture_usage, public.organization_catalog, public.edge_configuration_releases,
    public.edge_configuration_deliveries TO axonforge_runtime;
GRANT SELECT, INSERT, DELETE ON public.federated_redemptions, public.observations TO axonforge_runtime;
GRANT SELECT, INSERT, UPDATE ON public.actors, public.advisory_events, public.advisory_rules, public.assets,
    public.capture_usage_delivery, public.edge_credentials, public.edges, public.email_outbox,
    public.engineering_records, public.equipment_profiles, public.oem_profile_revisions, public.external_asset_references,
    public.identity_accounts, public.identity_sessions, public.observation_channels, public.partner_accounts,
    public.telemetry_retention, public.workspace_catalog, public.workspace_scopes TO axonforge_runtime;
GRANT SELECT, UPDATE ON public.scheduled_usage_coordination TO axonforge_runtime;
GRANT SELECT, INSERT, UPDATE ON public.vision_releases, public.operational_alert_policies TO axonforge_runtime;
GRANT SELECT, INSERT, UPDATE, DELETE ON public.api_rate_limit_windows TO axonforge_runtime;
GRANT SELECT, INSERT, UPDATE, DELETE ON public.asset_locations, public.core_bindings, public.customers,
    public.identity_roles, public.partner_sites, public.robot_model_structures, public.service_partners,
    public.sites, public.team_members, public.teams TO axonforge_runtime;
GRANT UPDATE (acknowledged_at) ON public.edge_configuration_deliveries TO axonforge_runtime;
GRANT UPDATE (name, updated_at, version) ON public.organization_catalog TO axonforge_runtime;
GRANT SELECT, INSERT, UPDATE ON public.identity_workspace_links, public.identity_invitations TO axonforge_runtime;
GRANT SELECT, INSERT, DELETE ON public.identity_account_roles TO axonforge_runtime;
GRANT EXECUTE ON FUNCTION public.identity_permissions(uuid,uuid,uuid) TO axonforge_runtime;
GRANT EXECUTE ON FUNCTION public.identity_linkable(uuid,uuid,uuid,timestamptz),
    public.identity_workspace_allowed(public.identity_sessions,timestamptz) TO axonforge_runtime;
COMMIT;
