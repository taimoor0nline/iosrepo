using Robotics.Application.Assets;
using Microsoft.AspNetCore.Mvc;
using Robotics.Application.Identity;
using static Robotics.Api.Identity.SessionAuthenticationHandler;
namespace Robotics.Api.Identity;
public static class EngineeringEndpoints
{
    public static void MapEngineering(this WebApplication app)
    {
        var group=app.MapGroup("/api/v1/engineering/{kind}").RequireAuthorization(Permissions.RegistryRead);
        group.AddEndpointFilter(async(ctx,next)=> {
            var actor=VerifiedSession(ctx.HttpContext);return actor.IsService||actor.IsPartner?Results.Forbid():await next(ctx);
        });
        group.AddEndpointFilter(AdministrationEndpoints.HandleErrors);
        group.MapGet("/",async(string kind,HttpContext ctx,IEngineeringRecords records,CancellationToken ct)=>{
            var r=ProtectedRegistryEndpoints.RequestFrom(ctx.Request.Query);
            return Results.Ok(await records.ListAsync(VerifiedSession(ctx).Scope,kind,new(r.ParseCommon(),ctx.Request.Query.ContainsKey("sortBy")?r.SortBy:null,r.Status),ct));
        });
        group.MapGet("/{id:guid}",async(string kind,Guid id,HttpContext ctx,IEngineeringRecords records,CancellationToken ct)=>{
            var row=await records.FindAsync(VerifiedSession(ctx).Scope,kind,id,ct);return row is null?Results.NotFound():Results.Ok(row);
        });
        group.MapGet("/{id:guid}/handover-package",async(string kind,Guid id,HttpContext ctx,IEngineeringRecords records,CancellationToken ct)=>{
            if(kind!="project")return Results.NotFound();
            var package=await records.HandoverPackageAsync(VerifiedSession(ctx).Scope,id,ct);
            return package is null?Results.NotFound():Results.Ok(package);
        });
        group.MapGet("/{id:guid}/pilot-workflow",async(string kind,Guid id,HttpContext ctx,IPilotWorkflow pilots,CancellationToken ct)=>{
            if(kind!="project")return Results.NotFound();
            return Results.Ok(await pilots.ReadAsync(VerifiedSession(ctx),id,ct));
        });
        group.MapGet("/{id:guid}/pilot-evidence",async(string kind,Guid id,HttpContext ctx,IEngineeringRecords records,CancellationToken ct)=>{
            if(kind!="project")return Results.NotFound();
            var report=await records.PilotReportAsync(VerifiedSession(ctx).Scope,id,ct);
            return report is null?Results.NotFound():Results.Ok(report);
        });
        group.MapGet("/{id:guid}/artifact",async(string kind,Guid id,HttpContext ctx,IStoredEvidence evidence,CancellationToken ct)=>Results.Ok(await evidence.VerifyAsync(VerifiedSession(ctx).Scope,kind,id,ct)));
        group.MapGet("/{id:guid}/artifact/download",async(string kind,Guid id,HttpContext ctx,IStoredEvidence evidence,CancellationToken ct)=>Results.Ok(await evidence.DownloadAsync(VerifiedSession(ctx).Scope,kind,id,ct)));
        var admin=group.MapGroup("").RequireAuthorization(Permissions.EngineeringManage);
        admin.MapPost("/{id:guid}/pilot-workflow",async(string kind,Guid id,PilotChange request,HttpContext ctx,IPilotWorkflow pilots,CancellationToken ct)=>{
            if(kind!="project")return Results.NotFound();
            return Results.Ok(await pilots.ChangeAsync(VerifiedSession(ctx),id,request,ct));
        });
        admin.MapPost("/{id:guid}/artifact",async(string kind,Guid id,AttachEvidence r,HttpContext ctx,IStoredEvidence evidence,CancellationToken ct)=>Results.Ok(await evidence.AttachAsync(VerifiedSession(ctx),kind,id,r,ct))).WithMetadata(new RequestSizeLimitAttribute(StoredEvidenceRules.MaxRequestBytes));
        admin.MapPost("/import-result",async(string kind,ImportResultManifest r,HttpContext ctx,IEngineeringRecords records,CancellationToken ct)=>{
            if(kind!="validation")return Results.NotFound();
            var row=await records.ImportResultAsync(VerifiedSession(ctx),r,ct);
            return Results.Created("/api/v1/engineering/validation/"+row.Id,row);
        });
        admin.MapPost("/",async(string kind,CreateEngineeringRecord r,HttpContext ctx,IEngineeringRecords records,CancellationToken ct)=>{
            var row=await records.CreateAsync(VerifiedSession(ctx),kind,r,ct);return Results.Created("/api/v1/engineering/"+kind+"/"+row.Id,row);
        });
        admin.MapPut("/{id:guid}",async(string kind,Guid id,EditEngineeringRecord r,HttpContext ctx,IEngineeringRecords records,CancellationToken ct)=>Results.Ok(await records.EditAsync(VerifiedSession(ctx),kind,id,r,ct)));
        admin.MapPost("/{id:guid}/link-test-case",async(string kind,Guid id,LinkValidationCase r,HttpContext ctx,IEngineeringRecords records,CancellationToken ct)=>{
            if(kind!="validation")return Results.NotFound();
            return Results.Ok(await records.LinkTestCaseAsync(VerifiedSession(ctx),id,r,ct));
        });
        admin.MapPost("/{id:guid}/record-calibration",async(string kind,Guid id,RecordJointCalibration r,HttpContext ctx,IEngineeringRecords records,CancellationToken ct)=>{
            if(kind!="robot-model")return Results.NotFound();
            var result=await records.RecordCalibrationAsync(VerifiedSession(ctx),id,r,ct);
            return Results.Created("/api/v1/engineering/validation/"+result.Id,result);
        });
        admin.MapPost("/{id:guid}/run-rehearsal",async(string kind,Guid id,RunVirtualRehearsal r,HttpContext ctx,IEngineeringRecords records,CancellationToken ct)=>{
            if(kind!="project")return Results.NotFound();
            var result=await records.RunRehearsalAsync(VerifiedSession(ctx),id,r,ct);
            return Results.Created("/api/v1/engineering/validation/"+result.Id,result);
        });
        admin.MapPost("/{id:guid}/reuse-checklist",async(string kind,Guid id,ReuseReviewedBom r,HttpContext ctx,IEngineeringRecords records,CancellationToken ct)=>{
            if(kind!="project")return Results.NotFound();
            return Results.Ok(await records.ReuseChecklistAsync(VerifiedSession(ctx),id,r,ct));
        });
        admin.MapPost("/{id:guid}/reuse-bom",async(string kind,Guid id,ReuseReviewedBom r,HttpContext ctx,IEngineeringRecords records,CancellationToken ct)=>{
            if(kind!="project")return Results.NotFound();
            return Results.Ok(await records.ReuseBomAsync(VerifiedSession(ctx),id,r,ct));
        });
        admin.MapPost("/{id:guid}/review",async(string kind,Guid id,ReviewEngineeringRecord r,HttpContext ctx,IEngineeringRecords records,CancellationToken ct)=>Results.Ok(await records.ReviewAsync(VerifiedSession(ctx),kind,id,r,ct)));
        admin.MapPost("/{id:guid}/retire",async(string kind,Guid id,ChangeEquipmentProfile r,HttpContext ctx,IEngineeringRecords records,CancellationToken ct)=>Results.Ok(await records.RetireAsync(VerifiedSession(ctx),kind,id,r,ct)));
    }
}
