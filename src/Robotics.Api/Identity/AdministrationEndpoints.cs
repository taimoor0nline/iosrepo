using Npgsql;
using Robotics.Api.Contracts;
using Robotics.Application.Identity;
using Robotics.Domain.Records;
using Robotics.Domain.Registry;
using static Robotics.Api.Identity.SessionAuthenticationHandler;

namespace Robotics.Api.Identity;

public static class AdministrationEndpoints
{
    public static void MapAdministration(this RouteGroupBuilder group)
    {
        var admin = group.MapGroup("").RequireAuthorization(Permissions.IdentityManage);
        admin.MapGet("/role-templates", () => Results.Ok(IdentityRules.Templates));
        admin.MapPost("/users", async (HttpContext ctx, CreateUser request, IUserAdministration users, CancellationToken ct) =>
        {
            var result = await users.CreateAsync(VerifiedSession(ctx), request, ct);
            return Results.Created($"/api/v1/identity/users/{result.Id}", result);
        });
        admin.MapPut("/users/{id:guid}", async (Guid id, EditUser request, HttpContext ctx, IUserAdministration users, CancellationToken ct) =>
            Results.Ok(await users.UpdateAsync(VerifiedSession(ctx), id, request, ct)));
        admin.MapPost("/users/{id:guid}/unlock", async (Guid id, RotateServiceCredential request, HttpContext ctx,
            IUserAdministration users, CancellationToken ct) => Results.Ok(await users.UnlockAsync(VerifiedSession(ctx), id, request.Version, ct)));
        admin.MapDelete("/users/{id:guid}", async (Guid id, Guid version, HttpContext ctx, IUserAdministration users, CancellationToken ct) =>
        {
            await users.DeleteAsync(VerifiedSession(ctx), id, version, ct);
            return Results.NoContent();
        });
        admin.MapPost("/roles", async (HttpContext ctx, CreateRole request, IRoleAdministration roles, CancellationToken ct) =>
        {
            var result = await roles.CreateAsync(VerifiedSession(ctx), request, ct);
            return Results.Created($"/api/v1/identity/roles/{result.Id}", result);
        });
        admin.MapPut("/roles/{id:guid}", async (Guid id, EditRole request, HttpContext ctx, IRoleAdministration roles, CancellationToken ct) =>
            Results.Ok(await roles.UpdateAsync(VerifiedSession(ctx), id, request, ct)));
        admin.MapDelete("/roles/{id:guid}", async (Guid id, Guid version, HttpContext ctx, IRoleAdministration roles, CancellationToken ct) =>
        {
            await roles.DeleteAsync(VerifiedSession(ctx), id, version, ct);
            return Results.NoContent();
        });
        group.MapGet("/profile", async (HttpContext ctx, IDirectoryQueries directory, CancellationToken ct) =>
        {
            var actor = VerifiedSession(ctx);
            if (actor.IsService) return Results.Forbid();
            var profile = await directory.AccountAsync(actor.Scope, ActorKind.User, actor.ActorId, ct);
            return profile is null ? Results.NotFound() :
                Results.Ok(new { profile.Id, profile.Username, profile.DisplayName, profile.Version });
        }).RequireAuthorization();
        group.MapPut("/me", async (EditProfile request, HttpContext ctx, IUserAdministration users, CancellationToken ct) =>
            Results.Ok(await users.ProfileAsync(VerifiedSession(ctx), request, ct))).RequireAuthorization();
    }

    internal static async ValueTask<object?> HandleErrors(EndpointFilterInvocationContext context, EndpointFilterDelegate next)
    {
        try { return await next(context); }
        catch (Robotics.Application.Email.EmailUnavailableException) { return Results.Problem(statusCode: 503, title: "Email delivery is disabled"); }
        catch (KeyNotFoundException) { return Results.Problem(statusCode: 404, title: "Record not found"); }
        catch (UnauthorizedAccessException) { return Results.Forbid(); }
        catch (SeatLimitException) { return Results.Problem(statusCode: 409, title: "Workspace seat limit reached"); }
        catch (SeatUnavailableException) { return Results.Problem(statusCode: 503, title: "Unable to verify workspace seat limit"); }
        catch (IdentityConflictException) { return Results.Problem(statusCode: 409, title: "Incompatible role or last administrator"); }
        catch (PostgresException ex) when (ex.SqlState is PostgresErrorCodes.UniqueViolation or PostgresErrorCodes.ForeignKeyViolation or PostgresErrorCodes.RestrictViolation)
        {
            return Results.Problem(statusCode: 409, title: "Identifier or assignment conflict");
        }
        catch (Exception ex) when (ex is ArgumentException or RecordVersionConflictException)
        {
            return Results.Problem(RegistryProblems.From(ex));
        }
    }
}
