using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Robotics.Infrastructure.Persistence.Migrations;

[DbContext(typeof(RegistryDbContext))]
[Migration("20261222000200_WorkspaceAccess")]
public sealed class WorkspaceAccess : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder) => migrationBuilder.Sql("""
        CREATE TABLE identity_workspace_links (
            id uuid PRIMARY KEY,
            home_org uuid NOT NULL, home_workspace uuid NOT NULL, home_account uuid NOT NULL,
            target_org uuid NOT NULL, target_workspace uuid NOT NULL, target_account uuid NOT NULL,
            created_at timestamptz NOT NULL, revoked_at timestamptz,
            FOREIGN KEY (home_org,home_workspace,home_account) REFERENCES identity_accounts ON DELETE RESTRICT,
            FOREIGN KEY (target_org,target_workspace,target_account) REFERENCES identity_accounts ON DELETE RESTRICT,
            CHECK ((home_org,home_workspace)<>(target_org,target_workspace))
        );
        CREATE UNIQUE INDEX ix_workspace_links_home ON identity_workspace_links
            (home_org,home_workspace,home_account,target_org,target_workspace) WHERE revoked_at IS NULL;
        CREATE INDEX ix_workspace_links_target ON identity_workspace_links
            (target_org,target_workspace,target_account) WHERE revoked_at IS NULL;

        -- Only the original local session can be suspended. Its previous token is destroyed on every switch.
        ALTER TABLE identity_sessions
            ADD COLUMN home_session_id uuid REFERENCES identity_sessions(id) ON DELETE RESTRICT,
            ADD COLUMN workspace_link_id uuid REFERENCES identity_workspace_links(id) ON DELETE RESTRICT,
            ADD COLUMN suspended boolean NOT NULL DEFAULT false,
            ADD CHECK ((home_session_id IS NULL)=(workspace_link_id IS NULL)),
            ADD CHECK (home_session_id IS NULL OR (home_session_id<>id AND NOT suspended AND NOT federated));
        CREATE UNIQUE INDEX ix_workspace_sessions_home ON identity_sessions(home_session_id)
            WHERE home_session_id IS NOT NULL AND revoked_at IS NULL;
        CREATE INDEX ix_workspace_sessions_link ON identity_sessions(workspace_link_id)
            WHERE workspace_link_id IS NOT NULL AND revoked_at IS NULL;

        CREATE FUNCTION identity_linkable(org uuid, work uuid, actor uuid, stamp timestamptz)
        RETURNS boolean LANGUAGE sql STABLE AS $$
            SELECT EXISTS (
                SELECT FROM identity_accounts a JOIN actors p USING (organization_id,workspace_id,id)
                WHERE (a.organization_id,a.workspace_id,a.id)=(org,work,actor)
                    AND p.kind=0 AND a.enabled AND a.deleted_at IS NULL AND a.password_hash IS NOT NULL
                    AND (a.locked_until IS NULL OR a.locked_until<=stamp)
                    AND NOT EXISTS (SELECT FROM partner_accounts pa
                        WHERE (pa.organization_id,pa.workspace_id,pa.account_id)=(org,work,actor)))
        $$;

        -- Revalidate both memberships and the original login on every use of a switched session.
        CREATE FUNCTION identity_workspace_allowed(s identity_sessions, stamp timestamptz)
        RETURNS boolean LANGUAGE sql STABLE AS $$
            SELECT NOT s.suspended AND (s.home_session_id IS NULL OR EXISTS (
                SELECT FROM identity_sessions h JOIN identity_workspace_links l
                    ON (l.home_org,l.home_workspace,l.home_account)=(h.organization_id,h.workspace_id,h.account_id)
                WHERE h.id=s.home_session_id AND h.home_session_id IS NULL AND h.suspended AND NOT h.federated
                    AND h.revoked_at IS NULL AND h.issued_at<=stamp AND h.expires_at>stamp
                    AND l.id=s.workspace_link_id AND l.revoked_at IS NULL
                    AND (l.target_org,l.target_workspace,l.target_account)=(s.organization_id,s.workspace_id,s.account_id)
                    AND identity_linkable(l.home_org,l.home_workspace,l.home_account,stamp)
                    AND identity_linkable(l.target_org,l.target_workspace,l.target_account,stamp)))
        $$;

        -- Revocations must also close the paired session. This includes administrator revocation,
        -- logout, unlink and changes to the account's role. Only suspended logins are paired.
        CREATE FUNCTION identity_close_workspace_sessions() RETURNS trigger LANGUAGE plpgsql AS $$
        BEGIN
            IF TG_TABLE_NAME='identity_workspace_links' THEN
                UPDATE identity_sessions SET revoked_at=NEW.revoked_at
                    WHERE workspace_link_id=NEW.id AND revoked_at IS NULL;
            ELSIF NEW.home_session_id IS NULL THEN
                UPDATE identity_sessions SET revoked_at=NEW.revoked_at
                    WHERE home_session_id=NEW.id AND revoked_at IS NULL;
            ELSE
                UPDATE identity_sessions SET revoked_at=NEW.revoked_at
                    WHERE id=NEW.home_session_id AND suspended AND revoked_at IS NULL;
            END IF;
            RETURN NEW;
        END $$;
        CREATE TRIGGER close_linked_sessions AFTER UPDATE OF revoked_at ON identity_workspace_links
            FOR EACH ROW WHEN (OLD.revoked_at IS NULL AND NEW.revoked_at IS NOT NULL)
            EXECUTE FUNCTION identity_close_workspace_sessions();
        CREATE TRIGGER close_paired_session AFTER UPDATE OF revoked_at ON identity_sessions
            FOR EACH ROW WHEN (OLD.revoked_at IS NULL AND NEW.revoked_at IS NOT NULL
                AND (OLD.home_session_id IS NOT NULL OR OLD.suspended))
            EXECUTE FUNCTION identity_close_workspace_sessions();

        -- Changing either account's credentials or eligibility requires fresh proof of both passwords.
        CREATE FUNCTION identity_invalidate_links() RETURNS trigger LANGUAGE plpgsql AS $$
        DECLARE affected uuid;
        BEGIN
            IF TG_TABLE_NAME='identity_accounts' THEN affected := NEW.id;
            ELSE affected := NEW.account_id;
            END IF;
            UPDATE identity_workspace_links SET revoked_at=now()
            WHERE revoked_at IS NULL AND (
                (home_org,home_workspace,home_account)=(NEW.organization_id,NEW.workspace_id,affected)
                OR (target_org,target_workspace,target_account)=(NEW.organization_id,NEW.workspace_id,affected));
            RETURN NEW;
        END $$;
        CREATE TRIGGER invalidate_account_links AFTER UPDATE OF password_hash,enabled,deleted_at ON identity_accounts
            FOR EACH ROW WHEN (OLD.password_hash IS DISTINCT FROM NEW.password_hash OR OLD.enabled<>NEW.enabled
                OR OLD.deleted_at IS DISTINCT FROM NEW.deleted_at) EXECUTE FUNCTION identity_invalidate_links();
        CREATE TRIGGER invalidate_partner_links AFTER INSERT OR UPDATE OF account_id ON partner_accounts
            FOR EACH ROW EXECUTE FUNCTION identity_invalidate_links();
        """);

    protected override void Down(MigrationBuilder migrationBuilder) => migrationBuilder.Sql("""
        DROP TRIGGER close_paired_session ON identity_sessions;
        DROP TRIGGER close_linked_sessions ON identity_workspace_links;
        DROP FUNCTION identity_close_workspace_sessions();
        DROP TRIGGER invalidate_partner_links ON partner_accounts;
        DROP TRIGGER invalidate_account_links ON identity_accounts;
        DROP FUNCTION identity_invalidate_links();
        DROP FUNCTION identity_workspace_allowed(identity_sessions,timestamptz);
        DROP FUNCTION identity_linkable(uuid,uuid,uuid,timestamptz);
        UPDATE identity_sessions SET revoked_at=now() WHERE revoked_at IS NULL AND (home_session_id IS NOT NULL OR suspended);
        ALTER TABLE identity_sessions DROP COLUMN suspended, DROP COLUMN home_session_id, DROP COLUMN workspace_link_id;
        DROP TABLE identity_workspace_links;
        """);
}
