using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
namespace Robotics.Infrastructure.Persistence.Migrations;
[DbContext(typeof(RegistryDbContext))]
[Migration("20261220002200_ChannelTemplateLineage")]
public sealed class ChannelTemplateLineage:Migration
{
    protected override void Up(MigrationBuilder m)=>m.Sql("""
      ALTER TABLE observation_channels ADD COLUMN template_channel_id uuid,ADD COLUMN template_channel_revision uuid,
        ADD COLUMN template_source_profile_id uuid,ADD COLUMN template_source_profile_revision uuid,
        ADD COLUMN template_target_profile_id uuid,ADD COLUMN template_target_profile_revision uuid,
        ADD COLUMN template_compatibility_reference varchar(120),
        ADD CONSTRAINT fk_channel_template_source FOREIGN KEY(organization_id,workspace_id,template_channel_id) REFERENCES observation_channels(organization_id,workspace_id,id),
        ADD CONSTRAINT fk_channel_template_source_profile FOREIGN KEY(organization_id,workspace_id,template_source_profile_id) REFERENCES equipment_profiles(organization_id,workspace_id,id),
        ADD CONSTRAINT fk_channel_template_target_profile FOREIGN KEY(organization_id,workspace_id,template_target_profile_id) REFERENCES equipment_profiles(organization_id,workspace_id,id),
        ADD CONSTRAINT ck_channel_template_lineage CHECK(
        num_nonnulls(template_channel_id,template_channel_revision,template_source_profile_id,template_source_profile_revision,template_target_profile_id,template_target_profile_revision,template_compatibility_reference) IN (0,7));
      CREATE FUNCTION guard_channel_template() RETURNS trigger LANGUAGE plpgsql AS $$ BEGIN
        IF ROW(NEW.template_channel_id,NEW.template_channel_revision,NEW.template_source_profile_id,NEW.template_source_profile_revision,
          NEW.template_target_profile_id,NEW.template_target_profile_revision,NEW.template_compatibility_reference) IS DISTINCT FROM
          ROW(OLD.template_channel_id,OLD.template_channel_revision,OLD.template_source_profile_id,OLD.template_source_profile_revision,
          OLD.template_target_profile_id,OLD.template_target_profile_revision,OLD.template_compatibility_reference) THEN
          RAISE EXCEPTION 'Channel template lineage is immutable' USING ERRCODE='check_violation';
        END IF;
        RETURN NEW;
      END $$;
      CREATE TRIGGER channel_template_guard BEFORE UPDATE ON observation_channels FOR EACH ROW EXECUTE FUNCTION guard_channel_template();
      """);
    protected override void Down(MigrationBuilder m)=>m.Sql("""
      DO $$ BEGIN IF EXISTS(SELECT 1 FROM observation_channels WHERE template_channel_id IS NOT NULL) THEN RAISE EXCEPTION 'Downgrade would discard channel template lineage'; END IF; END $$;
      DROP TRIGGER channel_template_guard ON observation_channels;DROP FUNCTION guard_channel_template();
      ALTER TABLE observation_channels DROP CONSTRAINT fk_channel_template_source,DROP CONSTRAINT fk_channel_template_source_profile,
      DROP CONSTRAINT fk_channel_template_target_profile,DROP CONSTRAINT ck_channel_template_lineage,
      DROP COLUMN template_channel_id,DROP COLUMN template_channel_revision,DROP COLUMN template_source_profile_id,DROP COLUMN template_source_profile_revision,
      DROP COLUMN template_target_profile_id,DROP COLUMN template_target_profile_revision,DROP COLUMN template_compatibility_reference;
      """);
}
