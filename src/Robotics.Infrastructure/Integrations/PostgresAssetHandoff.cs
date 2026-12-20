using System.Data;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using Robotics.Application.Identity;
using Robotics.Application.Integrations;
using Robotics.Application.Lists;
using Robotics.Domain.Records;
using Robotics.Infrastructure.Identity;
using Robotics.Infrastructure.Persistence;
using static Robotics.Infrastructure.Identity.PostgresLocalIdentity;
namespace Robotics.Infrastructure.Integrations;
public sealed class PostgresAssetHandoff(NpgsqlDataSource source,RegistryDbContext db,TimeProvider clock):IAssetHandoff
{
    private readonly IdentityWrite writes=new(source,clock);
    private IQueryable<ExternalReferenceEntry> Rows(RecordScope scope)=>db.Database.SqlQueryRaw<ExternalReferenceEntry>("""
      SELECT e.id AS "Id",e.asset_id AS "AssetId",a.code AS "AssetCode",e.system_type AS "SystemType",e.system_name AS "SystemName",e.external_id AS "ExternalId",
      e.reference AS "Reference",e.lifecycle AS "Lifecycle",e.created_by AS "CreatedBy",e.created_at AS "CreatedAt",e.updated_by AS "UpdatedBy",e.updated_at AS "UpdatedAt",e.version AS "Version"
      FROM external_asset_references e JOIN assets a ON (e.organization_id,e.workspace_id,e.asset_id)=(a.organization_id,a.workspace_id,a.id)
      WHERE e.organization_id=@org AND e.workspace_id=@work
      """,new NpgsqlParameter("org",scope.OrganizationId),new NpgsqlParameter("work",scope.WorkspaceId));
    public async Task<PageResult<ExternalReferenceEntry>> ListAsync(RecordScope scope,DirectoryFilters f,CancellationToken ct)
    {
        var all=Rows(scope);var filtered=f.ExternalReferences(all);
        await using var tx=await db.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead,ct);
        var total=await all.LongCountAsync(ct);var count=await filtered.LongCountAsync(ct);var page=await filtered.Skip(f.Query.Offset).Take(f.Query.PageSize).ToListAsync(ct);
        await tx.CommitAsync(ct);return new(page,f.Query.Page,f.Query.PageSize,count,total);
    }
    public Task<SavedIdentity> CreateAsync(SessionPrincipal actor,CreateExternalReference r,CancellationToken ct)
    {
        var data=ExternalReferenceRules.Validate(r.Data);var id=Guid.NewGuid();
        if(r.AssetId==Guid.Empty)throw new ArgumentException("Asset required.");
        return writes.ExecuteAsync(actor,id,async(c,tx,now,next)=>{
            await using var cmd=new NpgsqlCommand("""
              INSERT INTO external_asset_references(id,organization_id,workspace_id,asset_id,system_type,system_name,external_id,reference,lifecycle,created_by,created_at,updated_by,updated_at,version)
              SELECT @id,@org,@work,id,@type,@name,@external,@reference,'active',@actor,@now,@actor,@now,@next FROM assets WHERE organization_id=@org AND workspace_id=@work AND id=@asset
              """,c,tx);
            IdentityWrite.Bind(cmd,actor,id,now,next);Bind(cmd,data);cmd.Parameters.AddWithValue("asset",r.AssetId);
            if(await cmd.ExecuteNonQueryAsync(ct)!=1)throw new KeyNotFoundException();return "external-reference.created";
        },ct);
    }
    public Task<SavedIdentity> EditAsync(SessionPrincipal actor,Guid id,EditExternalReference r,CancellationToken ct)=>Change(actor,id,r.Version,ExternalReferenceRules.Validate(r.Data),ct);
    public Task<SavedIdentity> RetireAsync(SessionPrincipal actor,Guid id,ExternalReferenceVersion r,CancellationToken ct)=>Change(actor,id,r.Version,null,ct);
    private Task<SavedIdentity> Change(SessionPrincipal actor,Guid id,Guid version,ExternalReferenceData? data,CancellationToken ct){
        if(version==Guid.Empty)throw new ArgumentException("Version required.");
        return writes.ExecuteAsync(actor,id,async(c,tx,now,next)=>{
            var update=data is null?"lifecycle='retired'":"system_type=@type,system_name=@name,external_id=@external,reference=@reference";
            await using var cmd=new NpgsqlCommand($"UPDATE external_asset_references SET {update},version=@next,updated_by=@actor,updated_at=@now WHERE organization_id=@org AND workspace_id=@work AND id=@id AND version=@expected AND lifecycle='active'",c,tx);
            IdentityWrite.Bind(cmd,actor,id,now,next);cmd.Parameters.AddWithValue("expected",version);
            if(data is not null)Bind(cmd,data);
            if(await cmd.ExecuteNonQueryAsync(ct)!=1)throw new RecordVersionConflictException();return data is null?"external-reference.retired":"external-reference.edited";
        },ct);
    }
    private static void Bind(NpgsqlCommand cmd,ExternalReferenceData data){
        cmd.Parameters.AddWithValue("type",data.SystemType);cmd.Parameters.AddWithValue("name",data.SystemName);
        cmd.Parameters.AddWithValue("external",data.ExternalId);cmd.Parameters.AddWithValue("reference",data.Reference);
    }
    public async Task<AssetHandoff?> ExportAsync(RecordScope scope,Guid assetId,CancellationToken ct)
    {
        if(assetId==Guid.Empty)throw new ArgumentException("Asset required.");
        NpgsqlParameter[] Parameters()=>[new("org",scope.OrganizationId),new("work",scope.WorkspaceId),new("asset",assetId)];
        await using var tx=await db.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead,ct);
        var asset=await db.Database.SqlQueryRaw<HandoffAsset>("""
          SELECT id AS "Id",code AS "Code",name AS "Name",site_id AS "SiteId",CASE status WHEN 0 THEN 'planned' WHEN 1 THEN 'active' ELSE 'inactive' END AS "Status"
          FROM assets WHERE organization_id=@org AND workspace_id=@work AND id=@asset
          """,Parameters()).SingleOrDefaultAsync(ct);
        if(asset is null)return null;
        var profiles=await db.Database.SqlQueryRaw<HandoffProfile>("""
          SELECT id AS "Id",revision AS "Revision",approved_revision AS "ApprovedRevision",name AS "Name",manufacturer AS "Manufacturer",model AS "Model",document_reference AS "DocumentReference"
          FROM equipment_profiles WHERE organization_id=@org AND workspace_id=@work AND asset_id=@asset AND lifecycle='approved'
          """,Parameters()).OrderBy(x=>x.Revision).Take(1001).ToArrayAsync(ct);
        var channels=await db.Database.SqlQueryRaw<HandoffChannel>("""
          SELECT id AS "Id",approved_revision AS "ApprovedRevision",code AS "Code",name AS "Name",protocol AS "Protocol",unit AS "Unit",source_kind AS "SourceKind"
          FROM observation_channels WHERE organization_id=@org AND workspace_id=@work AND asset_id=@asset AND lifecycle='approved'
          """,Parameters()).OrderBy(x=>x.Code).Take(1001).ToArrayAsync(ct);
        var references=await Rows(scope).Where(x=>x.AssetId==assetId&&x.Lifecycle=="active").OrderBy(x=>x.Id)
          .Select(x=>new HandoffReference(x.SystemType,x.SystemName,x.ExternalId,x.Reference)).Take(1001).ToArrayAsync(ct);
        if(profiles.Length>1000||channels.Length>1000||references.Length>1000)throw new ArgumentException("Handoff exceeds 1,000 records per resource.");
        await tx.CommitAsync(ct);
        return new(1,"asset-engineering-handoff",scope.OrganizationId,scope.WorkspaceId,clock.GetUtcNow(),asset,profiles,channels,references);
    }
}
