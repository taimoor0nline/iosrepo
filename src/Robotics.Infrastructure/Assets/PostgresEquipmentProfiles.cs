using System.Data;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using Robotics.Application.Assets;
using Robotics.Application.Identity;
using Robotics.Application.Lists;
using Robotics.Domain.Records;
using Robotics.Infrastructure.Identity;
using Robotics.Infrastructure.Persistence;
using static Robotics.Infrastructure.Identity.PostgresLocalIdentity;

namespace Robotics.Infrastructure.Assets;

// Extends the existing R02 profile registry. These approvals concern documentation only.
public sealed class PostgresEquipmentProfiles(NpgsqlDataSource source,RegistryDbContext db,TimeProvider clock) : IEquipmentProfiles
{
    private readonly IdentityWrite writes=new(source,clock,Permissions.EngineeringManage);
    private IQueryable<EquipmentProfileEntry> Rows(RecordScope scope)=>db.Database.SqlQueryRaw<EquipmentProfileEntry>("""
        SELECT p.id AS "Id",p.asset_id AS "AssetId",a.code AS "AssetCode",p.revision AS "Revision",p.name AS "Name",
          p.manufacturer AS "Manufacturer",p.model AS "Model",p.document_reference AS "DocumentReference",p.lifecycle AS "Lifecycle",
          p.approval_reference AS "ApprovalReference",p.approved_revision AS "ApprovedRevision",p.approved_by AS "ApprovedBy",p.approved_at AS "ApprovedAt",
          p.copied_from_id AS "CopiedFromId",p.compatibility_reference AS "CompatibilityReference",p.created_by AS "CreatedBy",p.created_at AS "CreatedAt",p.updated_by AS "UpdatedBy",p.updated_at AS "UpdatedAt",p.version AS "Version"
        FROM equipment_profiles p JOIN assets a ON (p.organization_id,p.workspace_id,p.asset_id)=(a.organization_id,a.workspace_id,a.id)
        WHERE p.organization_id=@org AND p.workspace_id=@work
        """,new NpgsqlParameter("org",scope.OrganizationId),new NpgsqlParameter("work",scope.WorkspaceId));
    public Task<EquipmentProfileEntry?> FindAsync(RecordScope scope,Guid id,CancellationToken ct)=>Rows(scope).SingleOrDefaultAsync(x=>x.Id==id,ct);
    public async Task<PageResult<EquipmentProfileEntry>> ListAsync(RecordScope scope,DirectoryFilters filters,CancellationToken ct)
    {
        var all=Rows(scope); var filtered=filters.EquipmentProfiles(all);
        await using var tx=await db.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead,ct);
        var total=await all.LongCountAsync(ct); var count=await filtered.LongCountAsync(ct);
        var rows=await filtered.Skip(filters.Query.Offset).Take(filters.Query.PageSize).ToListAsync(ct);
        await tx.CommitAsync(ct);
        return new(rows,filters.Query.Page,filters.Query.PageSize,count,total);
    }
    private sealed record Fields(string Name,string Manufacturer,string Model,string Document);
    private static Fields Validate(string name,string maker,string model,string document)=>new(IdentityRules.Name(name),IdentityRules.Name(maker,120),IdentityRules.Name(model,120),IdentityRules.Name(document,200));
    private static void BindFields(NpgsqlCommand cmd,Fields f)
    {
        cmd.Parameters.AddWithValue("name",f.Name);cmd.Parameters.AddWithValue("maker",f.Manufacturer);
        cmd.Parameters.AddWithValue("model",f.Model);cmd.Parameters.AddWithValue("document",f.Document);
    }
    public Task<SavedIdentity> CreateAsync(SessionPrincipal actor,CreateEquipmentProfile r,CancellationToken ct)
    {
        if(r.AssetId==Guid.Empty||r.Revision<1)throw new ArgumentException("Asset and positive revision are required.");
        var fields=Validate(r.Name,r.Manufacturer,r.Model,r.DocumentReference);
        var id=Guid.NewGuid();
        return writes.ExecuteAsync(actor,id,async(c,tx,now,next)=>
        {
            await using var cmd=new NpgsqlCommand("""
                INSERT INTO equipment_profiles(id,organization_id,workspace_id,asset_id,revision,name,manufacturer,model,document_reference,
                  lifecycle,created_by,created_at,updated_by,updated_at,version)
                SELECT @id,@org,@work,id,@revision,@name,@maker,@model,@document,'draft',@actor,@now,@actor,@now,@next
                FROM assets WHERE organization_id=@org AND workspace_id=@work AND id=@asset
                """,c,tx);
            IdentityWrite.Bind(cmd,actor,id,now,next);BindFields(cmd,fields);
            cmd.Parameters.AddWithValue("asset",r.AssetId);cmd.Parameters.AddWithValue("revision",r.Revision);
            if(await cmd.ExecuteNonQueryAsync(ct)!=1)throw new KeyNotFoundException();
            return "equipment-profile.created";
        },ct);
    }
    public Task<SavedIdentity> ReuseAsync(SessionPrincipal actor,Guid sourceId,ReuseEquipmentProfile r,CancellationToken ct)
    {
        if(sourceId==Guid.Empty||r.Version==Guid.Empty||r.AssetId==Guid.Empty||r.Revision<1)throw new ArgumentException("Source version, target asset and positive revision required.");
        var reference=IdentityRules.Name(r.CompatibilityReference,120);
        var id=Guid.NewGuid();
        return writes.ExecuteAsync(actor,id,async(c,tx,now,next)=>{
            await using var cmd=new NpgsqlCommand("""
              INSERT INTO equipment_profiles(id,organization_id,workspace_id,asset_id,revision,name,manufacturer,model,document_reference,
                lifecycle,copied_from_id,compatibility_reference,created_by,created_at,updated_by,updated_at,version)
              SELECT @id,@org,@work,a.id,@revision,p.name,p.manufacturer,p.model,p.document_reference,
                'draft',p.id,@reference,@actor,@now,@actor,@now,@next
              FROM equipment_profiles p JOIN assets a ON (a.organization_id,a.workspace_id)=(p.organization_id,p.workspace_id)
              WHERE p.organization_id=@org AND p.workspace_id=@work AND p.id=@source AND p.version=@expected
                AND p.lifecycle='approved' AND a.id=@asset AND a.status<>2
              """,c,tx);
            IdentityWrite.Bind(cmd,actor,id,now,next);
            cmd.Parameters.AddWithValue("source",sourceId);cmd.Parameters.AddWithValue("expected",r.Version);
            cmd.Parameters.AddWithValue("asset",r.AssetId);cmd.Parameters.AddWithValue("revision",r.Revision);cmd.Parameters.AddWithValue("reference",reference);
            if(await cmd.ExecuteNonQueryAsync(ct)!=1)throw new RecordVersionConflictException();
            return "equipment-profile.reused-as-draft";
        },ct);
    }
    public Task<SavedIdentity> EditAsync(SessionPrincipal actor,Guid id,EditEquipmentProfile r,CancellationToken ct)=>
        Change(actor,id,r.Version,"edited",Validate(r.Name,r.Manufacturer,r.Model,r.DocumentReference),null,ct);
    public Task<SavedIdentity> ApproveAsync(SessionPrincipal actor,Guid id,ApproveEquipmentProfile r,CancellationToken ct)=>
        Change(actor,id,r.Version,"approved",null,IdentityRules.Name(r.ApprovalReference,120),ct);
    public Task<SavedIdentity> RetireAsync(SessionPrincipal actor,Guid id,ChangeEquipmentProfile r,CancellationToken ct)=>
        Change(actor,id,r.Version,"retired",null,null,ct);
    private Task<SavedIdentity> Change(SessionPrincipal actor,Guid id,Guid expected,string action,Fields? fields,string? approval,CancellationToken ct)=>
        writes.ExecuteAsync(actor,id,async(c,tx,now,next)=>
        {
            if(expected==Guid.Empty)throw new ArgumentException("Version is required.");
            var update=action switch
            {
                "edited"=>"name=@name,manufacturer=@maker,model=@model,document_reference=@document",
                "approved"=>"lifecycle='approved',approval_reference=@approval,approved_revision=@next,approved_by=@actor,approved_at=@now",
                "retired"=>"lifecycle='retired'",
                _=>throw new InvalidOperationException()
            };
            var condition=action switch
            {
                "approved"=>"lifecycle='draft' AND manufacturer IS NOT NULL AND model IS NOT NULL AND document_reference IS NOT NULL",
                "edited"=>"lifecycle='draft'",
                _=>"lifecycle<>'retired'"
            };
            // Only fixed SQL fragments above; user data remains bound parameters.
            await using var cmd=new NpgsqlCommand($"UPDATE equipment_profiles SET {update},updated_by=@actor,updated_at=@now,version=@next WHERE organization_id=@org AND workspace_id=@work AND id=@id AND version=@expected AND {condition}",c,tx);
            IdentityWrite.Bind(cmd,actor,id,now,next);cmd.Parameters.AddWithValue("expected",expected);
            if(fields is not null)BindFields(cmd,fields);
            if(approval is not null)cmd.Parameters.AddWithValue("approval",approval);
            if(await cmd.ExecuteNonQueryAsync(ct)!=1)
            {
                await using var exists=new NpgsqlCommand("SELECT 1 FROM equipment_profiles WHERE organization_id=@org AND workspace_id=@work AND id=@id",c,tx);
                Scope(exists,actor.Scope);exists.Parameters.AddWithValue("id",id);
                if(await exists.ExecuteScalarAsync(ct) is null)throw new KeyNotFoundException();
                throw new RecordVersionConflictException();
            }
            return "equipment-profile."+action;
        },ct);
}
