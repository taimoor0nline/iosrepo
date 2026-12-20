using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Robotics.Infrastructure.Persistence.Migrations;
[DbContext(typeof(RegistryDbContext))]
[Migration("20261220002900_IndustryDocumentation")]
public sealed class IndustryDocumentation:Migration
{
    private const string Original="'owner-authorization','oem-interface-review','hazard-assessment','isolation-plan','protective-function-review','operator-qualification','site-security-review'";
    private const string Added="'mobile-platform-review','hydraulic-isolation-review','field-communications-review','operational-envelope-review','process-interface-review','hazardous-area-review','customer-handover-review'";
    private static string Guard(string categories)=>$"""
      CREATE OR REPLACE FUNCTION guard_independent_checklist_review() RETURNS trigger LANGUAGE plpgsql AS $$ BEGIN
        IF NEW.kind='checklist' AND NEW.category IN ({categories}) AND NEW.lifecycle='reviewed' THEN
          IF TG_OP='INSERT' THEN RAISE EXCEPTION 'Checklist must start as draft' USING ERRCODE='check_violation'; END IF;
          IF OLD.lifecycle='draft' AND (NEW.reviewed_by IS NULL OR NEW.reviewed_by=OLD.created_by OR NEW.reviewed_by=OLD.updated_by OR NEW.category IS DISTINCT FROM OLD.category)
            THEN RAISE EXCEPTION 'Independent documentation reviewer required' USING ERRCODE='check_violation'; END IF;
        END IF;
        RETURN NEW;
      END $$;
      """;
    protected override void Up(MigrationBuilder m)
    {
        m.Sql("ALTER TABLE engineering_records ADD CONSTRAINT ck_project_industry CHECK(kind<>'project' OR category IS NULL OR category IN ('general','construction','mining','manufacturing','oil-gas'))");
        m.Sql(Guard(Original+","+Added));
    }
    protected override void Down(MigrationBuilder m)
    {
        m.Sql($"DO $$ BEGIN IF EXISTS(SELECT 1 FROM engineering_records WHERE (kind='project' AND category IS NOT NULL) OR (kind='checklist' AND category IN ({Added}))) THEN RAISE EXCEPTION 'Downgrade would discard industry documentation protection'; END IF; END $$;");
        m.Sql(Guard(Original));m.Sql("ALTER TABLE engineering_records DROP CONSTRAINT ck_project_industry");
    }
}
