using Microsoft.EntityFrameworkCore;
using Npgsql;
using NpgsqlTypes;
using Robotics.Application.Identity;
using Robotics.Application.Integrations;
using Robotics.Application.Lists;
using Robotics.Application.Workspaces;
using Robotics.Domain.Records;
using Robotics.Infrastructure.Identity;
using Robotics.Infrastructure.Persistence;
using static Robotics.Infrastructure.Identity.PostgresLocalIdentity;

namespace Robotics.Infrastructure.Workspaces;

public sealed class PostgresWorkspaceCatalog(NpgsqlDataSource source, RegistryDbContext db, TimeProvider clock, CorePlatformSettings core) : IWorkspaceCatalog
{
    private readonly IdentityWrite writes=new(source,clock);

    public Task<WorkspaceContext?> ContextAsync(RecordScope scope,CancellationToken ct) =>
        db.Database.SqlQueryRaw<WorkspaceContext>("""
            SELECT o.id AS "OrganizationId",o.name AS "OrganizationName",w.workspace_id AS "WorkspaceId",
                w.name AS "WorkspaceName",w.version AS "Version",@core_mapped AS "CorePlatformMapped"
            FROM workspace_catalog w JOIN organization_catalog o ON o.id=w.organization_id
            WHERE w.organization_id=@catalog_org AND w.workspace_id=@catalog_work
            """,new NpgsqlParameter("catalog_org",scope.OrganizationId),new NpgsqlParameter("catalog_work",scope.WorkspaceId),new NpgsqlParameter("core_mapped",core.IsMapped(scope))).SingleOrDefaultAsync(ct);

    public Task<SavedIdentity> RenameAsync(SessionPrincipal principal,RenameWorkspace request,CancellationToken ct)
    {
        var name=IdentityRules.Name(request.Name);
        return writes.ExecuteAsync(principal,principal.Scope.WorkspaceId,async(c,tx,now,next)=>
        {
            await using var cmd=new NpgsqlCommand("""
                UPDATE workspace_catalog SET name=@name,updated_by=@actor,updated_at=@now,version=@next
                WHERE organization_id=@org AND workspace_id=@work AND version=@version
                """,c,tx);
            IdentityWrite.Bind(cmd,principal,principal.Scope.WorkspaceId,now,next);
            cmd.Parameters.AddWithValue("name",name);
            cmd.Parameters.AddWithValue("version",request.Version);
            if (await cmd.ExecuteNonQueryAsync(ct)!=1) throw new RecordVersionConflictException();
            return "workspace.renamed";
        },ct);
    }

    public Task<PageResult<WorkspaceEntry>> ListAsync(RecordScope scope,WorkspaceResource resource,DirectoryFilters filters,CancellationToken ct,Guid? locationSite=null) =>
        WorkspaceQueries.ListAsync(db,scope,resource,filters,ct,locationSite);
    public Task<WorkspaceEntry?> FindAsync(RecordScope scope,WorkspaceResource resource,Guid id,CancellationToken ct) =>
        WorkspaceQueries.FindAsync(db,scope,resource,id,ct);

    private static bool IsAssociation(WorkspaceResource resource) => resource is WorkspaceResource.TeamMembers or WorkspaceResource.PartnerAccounts or WorkspaceResource.PartnerSites or WorkspaceResource.CoreBindings;
    private static string? ParentColumn(WorkspaceResource resource) => resource switch
    {
        WorkspaceResource.Sites=>"customer_id", WorkspaceResource.Locations=>"site_id",
        WorkspaceResource.TeamMembers=>"team_id", WorkspaceResource.PartnerAccounts=>"partner_id",
        WorkspaceResource.PartnerSites=>"partner_account_id", _=>null
    };
    private static string? ParentTable(WorkspaceResource resource) => resource switch
    {
        WorkspaceResource.Sites=>"customers", WorkspaceResource.Locations=>"sites",
        WorkspaceResource.TeamMembers=>"teams", WorkspaceResource.PartnerAccounts=>"service_partners",
        WorkspaceResource.PartnerSites=>"partner_accounts", _=>null
    };

    private static async Task ValidateReferences(NpgsqlConnection c,NpgsqlTransaction tx,RecordScope scope,
        WorkspaceResource resource,WorkspaceInput input,CancellationToken ct)
    {
        var parent=ParentTable(resource);
        if (input.InternalAccount is not null && resource!=WorkspaceResource.PartnerAccounts)
            throw new ArgumentException("Unexpected account classification.");
        if (input.InternalAccount==true && input.ParentId is not null)
            throw new ArgumentException("An internal account cannot have a service partner.");
        if (parent is not null && input.InternalAccount!=true && !(resource==WorkspaceResource.Sites && input.ParentId is null))
            await RequireReference(c,tx,scope,parent,input.ParentId,false,ct);
        if (parent is null && input.ParentId is not null) throw new ArgumentException("Unexpected parent.");
        if(resource==WorkspaceResource.CoreBindings)
        {
            if (input.AccountId is null || input.AccountId==Guid.Empty) throw new ArgumentException("A service account is required.");
            await using var check=new NpgsqlCommand("""
                SELECT 1 FROM identity_accounts a JOIN actors p USING(organization_id,workspace_id,id)
                WHERE a.organization_id=@org AND a.workspace_id=@work AND a.id=@account AND p.kind=1
                    AND a.enabled AND a.deleted_at IS NULL AND @read=ANY(identity_permissions(a.organization_id,a.workspace_id,a.id))
                """,c,tx);
            Scope(check,scope);check.Parameters.AddWithValue("account",input.AccountId.Value);
            check.Parameters.AddWithValue("read",Permissions.RegistryRead);
            if(await check.ExecuteScalarAsync(ct) is null) throw new KeyNotFoundException();
        }
        else if (resource is WorkspaceResource.TeamMembers or WorkspaceResource.PartnerAccounts)
            await RequireReference(c,tx,scope,"identity_accounts",input.AccountId,true,ct);
        else if (input.AccountId is not null) throw new ArgumentException("Unexpected account.");
        if (resource==WorkspaceResource.PartnerSites)
        {
            await RequireReference(c,tx,scope,"sites",input.SiteId,false,ct);
            await ValidateAssets(c,tx,scope,input,ct);
        }
        else if (input.SiteId is not null || input.RestrictAssets is not null || input.AssetIds is not null)
            throw new ArgumentException("Unexpected site or asset selection.");
    }

    private static async Task ValidateAssets(NpgsqlConnection c,NpgsqlTransaction tx,RecordScope scope,
        WorkspaceInput input,CancellationToken ct)
    {
        if ((input.RestrictAssets==true) != (input.AssetIds is not null))
            throw new ArgumentException("Restricted grants require an explicit asset list. Whole-site grants cannot include a list.");
        if (input.AssetIds is not { Length: > 0 } ids) return;
        if (ids.Length>256 || ids.Contains(Guid.Empty) || ids.Distinct().Count()!=ids.Length)
            throw new ArgumentException("Select up to 256 distinct assets from the site.");
        await using var check=new NpgsqlCommand("""
            SELECT count(*) FROM assets WHERE organization_id=@org AND workspace_id=@work
                AND site_id=@site AND id=ANY(@assets)
            """,c,tx);
        Scope(check,scope);
        check.Parameters.AddWithValue("site",input.SiteId!.Value);
        check.Parameters.AddWithValue("assets",ids);
        if (await check.ExecuteScalarAsync(ct) is not long count || count!=ids.Length)
            throw new KeyNotFoundException();
    }

    private static async Task RequireReference(NpgsqlConnection c,NpgsqlTransaction tx,RecordScope scope,string table,Guid? id,bool account,CancellationToken ct)
    {
        if (id is null || id==Guid.Empty) throw new ArgumentException("An assignment reference is required.");
        // Only resource descriptors supply table identifiers, never request text.
        var sql=account ? """
            SELECT 1 FROM identity_accounts a JOIN actors p USING(organization_id,workspace_id,id)
            WHERE a.organization_id=@org AND a.workspace_id=@work AND a.id=@ref AND p.kind=0 AND a.enabled AND a.deleted_at IS NULL
            """ : $"SELECT 1 FROM {table} WHERE organization_id=@org AND workspace_id=@work AND id=@ref";
        await using var cmd=new NpgsqlCommand(sql,c,tx);
        Scope(cmd,scope);cmd.Parameters.AddWithValue("ref",id.Value);
        if(await cmd.ExecuteScalarAsync(ct) is null) throw new KeyNotFoundException();
    }
    private static void InputParameters(NpgsqlCommand cmd,WorkspaceInput input, string? code,string? name)
    {
        cmd.Parameters.AddWithValue("code",NpgsqlDbType.Text,(object?)code??DBNull.Value);
        cmd.Parameters.AddWithValue("name",NpgsqlDbType.Text,(object?)name??DBNull.Value);
        cmd.Parameters.AddWithValue("parent",NpgsqlDbType.Uuid,(object?)input.ParentId??DBNull.Value);
        cmd.Parameters.AddWithValue("account",NpgsqlDbType.Uuid,(object?)input.AccountId??DBNull.Value);
        cmd.Parameters.AddWithValue("site",NpgsqlDbType.Uuid,(object?)input.SiteId??DBNull.Value);
        cmd.Parameters.AddWithValue("assets",NpgsqlDbType.Array|NpgsqlDbType.Uuid,(object?)input.AssetIds??DBNull.Value);
    }

    public Task<SavedIdentity> CreateAsync(SessionPrincipal principal,WorkspaceResource resource,WorkspaceInput input,CancellationToken ct)
    {
        if (resource==WorkspaceResource.PartnerAccounts && input.AccountId==principal.ActorId)
            throw new IdentityConflictException();
        var id=Guid.NewGuid();var table=WorkspaceQueries.For(resource).Table;var association=IsAssociation(resource);
        var code=association?null:IdentityRules.Name(input.Code!,64);
        var name=association?null:IdentityRules.Name(input.Name!);
        if(resource==WorkspaceResource.CoreBindings)
        {
            if(!CorePlatformSettings.ValidPublicId(input.TenantPublicId)||!CorePlatformSettings.ValidPublicId(input.KeyPublicId))
                throw new ArgumentException("Valid CorePlatform public IDs are required.");
            if(!core.IsMapped(principal.Scope,input.TenantPublicId)) throw new UnauthorizedAccessException();
        }
        else if(input.TenantPublicId is not null||input.KeyPublicId is not null) throw new ArgumentException("Unexpected external identifiers.");
        return writes.ExecuteAsync(principal,id,async(c,tx,now,next)=>
        {
            await ValidateReferences(c,tx,principal.Scope,resource,input,ct);
            var fields=association?"":",code,name";var values=association?"":",@code,@name";
            if(ParentColumn(resource) is { } parent){fields+=","+parent;values+=",@parent";}
            if(resource is WorkspaceResource.TeamMembers or WorkspaceResource.PartnerAccounts){fields+=",account_id";values+=",@account";}
            if(resource==WorkspaceResource.PartnerSites){fields+=",site_id,asset_ids";values+=",@site,@assets";}
            if(resource==WorkspaceResource.CoreBindings){fields+=",account_id,tenant_public_id,key_public_id";values+=",@account,@tenant,@key";}
            await using var cmd=new NpgsqlCommand($"""
                INSERT INTO {table}(id,organization_id,workspace_id,created_by,created_at,updated_by,updated_at,version{fields})
                VALUES (@id,@org,@work,@actor,@now,@actor,@now,@next{values})
                """,c,tx);
            IdentityWrite.Bind(cmd,principal,id,now,next);InputParameters(cmd,input,code,name);
            if(resource==WorkspaceResource.CoreBindings)
            {
                cmd.Parameters.AddWithValue("tenant",input.TenantPublicId!);
                cmd.Parameters.AddWithValue("key",input.KeyPublicId!);
            }
            await cmd.ExecuteNonQueryAsync(ct);
            return resource switch
            {
                WorkspaceResource.CoreBindings => "core.binding.created",
                WorkspaceResource.PartnerAccounts => input.InternalAccount==true ? "staff.restricted" : "partner.restricted",
                WorkspaceResource.PartnerSites => input.RestrictAssets==true ? "grant.assets.created" : "grant.site.created",
                _ => "catalog.created"
            };
        },ct);
    }

    public Task<SavedIdentity> UpdateAsync(SessionPrincipal principal,WorkspaceResource resource,Guid id,WorkspaceInput input,CancellationToken ct)
    {
        if(resource==WorkspaceResource.PartnerSites) return UpdateGrantAsync(principal,id,input,ct);
        if(IsAssociation(resource))throw new ArgumentException("Assignments are immutable; remove and recreate.");
        var table=WorkspaceQueries.For(resource).Table;
        var code=IdentityRules.Name(input.Code!,64);var name=IdentityRules.Name(input.Name!);
        return writes.ExecuteAsync(principal,id,async(c,tx,now,next)=>
        {
            await RequireCurrent(c,tx,principal.Scope,table,id,input.Version??Guid.Empty,ct);
            await ValidateReferences(c,tx,principal.Scope,resource,input,ct);
            var parent=ParentColumn(resource) is { } column ? $",{column}=@parent":"";
            await using var cmd=new NpgsqlCommand($"""
                UPDATE {table} SET code=@code,name=@name,updated_by=@actor,updated_at=@now,version=@next{parent}
                WHERE organization_id=@org AND workspace_id=@work AND id=@id
                """,c,tx);
            IdentityWrite.Bind(cmd,principal,id,now,next);InputParameters(cmd,input,code,name);
            await cmd.ExecuteNonQueryAsync(ct);return "catalog.updated";
        },ct);
    }

    private Task<SavedIdentity> UpdateGrantAsync(SessionPrincipal principal,Guid id,WorkspaceInput input,CancellationToken ct)
    {
        // Older clients cannot accidentally widen a restricted grant by omitting the access mode.
        if (input.RestrictAssets is null) throw new ArgumentException("Choose whole-site or selected-asset access.");
        return writes.ExecuteAsync(principal,id,async(c,tx,now,next)=>
        {
            await RequireCurrent(c,tx,principal.Scope,"partner_sites",id,input.Version??Guid.Empty,ct);
            await ValidateReferences(c,tx,principal.Scope,WorkspaceResource.PartnerSites,input,ct);
            await using var cmd=new NpgsqlCommand("""
                UPDATE partner_sites SET asset_ids=@assets,updated_by=@actor,updated_at=@now,version=@next
                WHERE organization_id=@org AND workspace_id=@work AND id=@id
                  AND partner_account_id=@parent AND site_id=@site
                """,c,tx);
            IdentityWrite.Bind(cmd,principal,id,now,next);
            InputParameters(cmd,input,null,null);
            if(await cmd.ExecuteNonQueryAsync(ct)!=1) throw new ArgumentException("The grant account and site cannot change.");
            return input.RestrictAssets==true ? "grant.assets.updated" : "grant.site.updated";
        },ct);
    }

    public Task DeleteAsync(SessionPrincipal principal,WorkspaceResource resource,Guid id,Guid version,CancellationToken ct)
    {
        var table=WorkspaceQueries.For(resource).Table;
        return writes.ExecuteAsync(principal,id,async(c,tx,now,next)=>
        {
            await RequireCurrent(c,tx,principal.Scope,table,id,version,ct);
            // A restriction must never disappear and thereby elevate an account.
            if(resource==WorkspaceResource.PartnerAccounts)throw new IdentityConflictException();
            await using var cmd=new NpgsqlCommand($"DELETE FROM {table} WHERE organization_id=@org AND workspace_id=@work AND id=@id",c,tx);
            Scope(cmd,principal.Scope);cmd.Parameters.AddWithValue("id",id);
            await cmd.ExecuteNonQueryAsync(ct);
            return resource switch
            {
                WorkspaceResource.CoreBindings => "core.binding.deleted",
                WorkspaceResource.PartnerSites => "grant.revoked",
                _ => "catalog.deleted"
            };
        },ct);
    }

    private static async Task RequireCurrent(NpgsqlConnection c,NpgsqlTransaction tx,RecordScope scope,string table,Guid id,Guid version,CancellationToken ct)
    {
        await using var cmd=new NpgsqlCommand($"SELECT version FROM {table} WHERE organization_id=@org AND workspace_id=@work AND id=@id FOR UPDATE",c,tx);
        Scope(cmd,scope);cmd.Parameters.AddWithValue("id",id);
        if(await cmd.ExecuteScalarAsync(ct) is not Guid current) throw new KeyNotFoundException();
        IdentityWrite.RequireCurrent(version,current);
    }
}
